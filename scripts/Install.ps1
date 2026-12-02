[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string]$Inbox,

    [ValidateNotNullOrEmpty()]
    [string]$Operator = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name,

    [string]$PackageRoot,

    [switch]$UseExistingProvisionedInbox,
    [switch]$NoStart
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrEmpty($PackageRoot)) { $PackageRoot = $PSScriptRoot }
if (-not $WhatIfPreference) {
    $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw 'Run the installer from an elevated PowerShell window.'
    }
}

function Get-IdentitySid([string]$Identity) {
    return ([System.Security.Principal.NTAccount]::new($Identity)).Translate([System.Security.Principal.SecurityIdentifier])
}

function Test-ChildPath([string]$Child, [string]$Parent) {
    $childPath = [IO.Path]::GetFullPath($Child).TrimEnd([char[]]@('\', '/'))
    $parentPath = [IO.Path]::GetFullPath($Parent).TrimEnd([char[]]@('\', '/'))
    return $childPath.Equals($parentPath, [StringComparison]::OrdinalIgnoreCase) -or
        $childPath.StartsWith($parentPath + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}

function Assert-RegularDirectory([string]$Path, [string]$Description) {
    $item = Get-Item -LiteralPath $Path
    if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "$Description must be a regular directory and not a reparse point."
    }
}

function Get-ProvisionedRules([System.Security.Principal.SecurityIdentifier]$OperatorSid) {
    return @(
        @{ Identity = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-18'); Rights = [System.Security.AccessControl.FileSystemRights]::FullControl },
        @{ Identity = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'); Rights = [System.Security.AccessControl.FileSystemRights]::FullControl },
        @{ Identity = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-19'); Rights = [System.Security.AccessControl.FileSystemRights]::Modify },
        @{ Identity = $OperatorSid; Rights = [System.Security.AccessControl.FileSystemRights]::Modify }
    )
}

function New-DedicatedInboxAcl([System.Security.Principal.SecurityIdentifier]$OperatorSid) {
    $acl = [System.Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true, $false)

    foreach ($rule in Get-ProvisionedRules $OperatorSid) {
        $accessRule = [System.Security.AccessControl.FileSystemAccessRule]::new(
            $rule.Identity,
            $rule.Rights,
            [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit',
            [System.Security.AccessControl.PropagationFlags]::None,
            [System.Security.AccessControl.AccessControlType]::Allow)
        [void]$acl.AddAccessRule($accessRule)
    }

    return $acl
}

function New-DirectoryWithAcl([string]$Path, [System.Security.AccessControl.DirectorySecurity]$Acl) {
    $directory = [IO.DirectoryInfo]::new($Path)
    if ($PSVersionTable.PSEdition -eq 'Core') {
        [IO.FileSystemAclExtensions]::Create($directory, $Acl)
    } else {
        $directory.Create($Acl)
    }
}

function New-DedicatedInbox([string]$Path, [System.Security.Principal.SecurityIdentifier]$OperatorSid) {
    New-DirectoryWithAcl $Path (New-DedicatedInboxAcl $OperatorSid)
}

function Assert-ProtectedWorkspaceDirectory([string]$Path, [string]$Description) {
    Assert-RegularDirectory $Path $Description
    $broadSids = @('S-1-1-0', 'S-1-5-7', 'S-1-5-11', 'S-1-5-32-545', 'S-1-5-32-546')
    $writeRights = [System.Security.AccessControl.FileSystemRights]::Modify -bor
        [System.Security.AccessControl.FileSystemRights]::WriteData -bor
        [System.Security.AccessControl.FileSystemRights]::AppendData -bor
        [System.Security.AccessControl.FileSystemRights]::FullControl
    foreach ($rule in (Get-Acl -LiteralPath $Path).GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Allow -and
            $broadSids -contains $rule.IdentityReference.Value -and
            ($rule.FileSystemRights -band $writeRights) -ne 0) {
            throw "$Description grants broad write access and cannot be adopted as product data."
        }
    }
}

function New-ProtectedWorkspaceDirectory([string]$Path, [System.Security.Principal.SecurityIdentifier]$OperatorSid) {
    New-DirectoryWithAcl $Path (New-DedicatedInboxAcl $OperatorSid)
}

function New-SystemDataAcl([System.Security.Principal.SecurityIdentifier]$OperatorSid) {
    $acl = [System.Security.AccessControl.DirectorySecurity]::new()
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($rule in @(
        @{ Identity = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-18'); Rights = [System.Security.AccessControl.FileSystemRights]::FullControl },
        @{ Identity = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-32-544'); Rights = [System.Security.AccessControl.FileSystemRights]::FullControl },
        @{ Identity = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-19'); Rights = [System.Security.AccessControl.FileSystemRights]::ReadAndExecute },
        @{ Identity = $OperatorSid; Rights = [System.Security.AccessControl.FileSystemRights]::ReadAndExecute }
    )) {
        $accessRule = [System.Security.AccessControl.FileSystemAccessRule]::new(
            $rule.Identity,
            $rule.Rights,
            [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit',
            [System.Security.AccessControl.PropagationFlags]::None,
            [System.Security.AccessControl.AccessControlType]::Allow)
        [void]$acl.AddAccessRule($accessRule)
    }
    return $acl
}

function New-SystemDataDirectory([string]$Path, [System.Security.Principal.SecurityIdentifier]$OperatorSid) {
    New-DirectoryWithAcl $Path (New-SystemDataAcl $OperatorSid)
}

function Assert-ProtectedSystemDataDirectory([string]$Path, [System.Security.Principal.SecurityIdentifier]$OperatorSid) {
    Assert-RegularDirectory $Path 'The settings directory'
    $acl = Get-Acl -LiteralPath $Path
    $broadSids = @('S-1-1-0', 'S-1-5-7', 'S-1-5-11', 'S-1-5-32-545', 'S-1-5-32-546')
    $writeRights = [System.Security.AccessControl.FileSystemRights]::Modify -bor
        [System.Security.AccessControl.FileSystemRights]::WriteData -bor
        [System.Security.AccessControl.FileSystemRights]::AppendData -bor
        [System.Security.AccessControl.FileSystemRights]::FullControl

    foreach ($rule in $acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Allow -and
            $broadSids -contains $rule.IdentityReference.Value -and
            ($rule.FileSystemRights -band $writeRights) -ne 0) {
            throw 'The settings directory grants broad write access; refusing to store protected configuration there.'
        }
    }
}

function Assert-ProvisionedInbox([string]$Path, [System.Security.Principal.SecurityIdentifier]$OperatorSid) {
    Assert-RegularDirectory $Path 'The existing inbox'
    $acl = Get-Acl -LiteralPath $Path
    $broadSids = @('S-1-1-0', 'S-1-5-7', 'S-1-5-11', 'S-1-5-32-545', 'S-1-5-32-546')

    foreach ($rule in $acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier])) {
        if ($rule.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Allow -and
            $broadSids -contains $rule.IdentityReference.Value) {
            Write-Warning 'The explicitly reused inbox grants broad access. Existing scanner access will be preserved; review that ACL with the installer operator.'
        }
    }
}

function Grant-RequiredInboxAccess([string]$Path, [System.Security.Principal.SecurityIdentifier]$OperatorSid) {
    $acl = Get-Acl -LiteralPath $Path
    foreach ($required in @(
        @{ Identity = [System.Security.Principal.SecurityIdentifier]::new('S-1-5-19'); Rights = [System.Security.AccessControl.FileSystemRights]::Modify },
        @{ Identity = $OperatorSid; Rights = [System.Security.AccessControl.FileSystemRights]::Modify }
    )) {
        $hasRequiredAccess = $acl.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]) |
            Where-Object {
                $_.AccessControlType -eq [System.Security.AccessControl.AccessControlType]::Allow -and
                $_.IdentityReference.Value -eq $required.Identity.Value -and
                ($_.FileSystemRights -band $required.Rights) -eq $required.Rights
            } | Select-Object -First 1
        if (-not $hasRequiredAccess) {
            $accessRule = [System.Security.AccessControl.FileSystemAccessRule]::new(
                $required.Identity,
                $required.Rights,
                [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit',
                [System.Security.AccessControl.PropagationFlags]::None,
                [System.Security.AccessControl.AccessControlType]::Allow)
            [void]$acl.AddAccessRule($accessRule)
        }
    }

    Set-Acl -LiteralPath $Path -AclObject $acl
}

function Assert-PackageDirectory([string]$Path, [string]$Description) {
    Assert-RegularDirectory $Path $Description
    if (Get-ChildItem -LiteralPath $Path -Recurse -Force -Attributes ReparsePoint) {
        throw "$Description cannot contain reparse points."
    }
}

function Copy-PackageDirectory([string]$Source, [string]$Destination) {
    Get-ChildItem -LiteralPath $Source -Force | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $Destination -Recurse -Force
    }
}

function Get-PackageFileList([string]$PackagePath, [string]$Folder) {
    $source = Join-Path $PackagePath $Folder
    return @(
        Get-ChildItem -LiteralPath $source -File -Recurse -Force | ForEach-Object {
            Join-Path $Folder $_.FullName.Substring($source.Length).TrimStart('\', '/')
        }
    )
}

if (-not [Environment]::Is64BitOperatingSystem) { throw 'PDF Manager requires 64-bit Windows.' }
if (-not [IO.Path]::IsPathRooted($Inbox) -or -not (Test-Path -LiteralPath $Inbox -IsValid)) {
    throw 'Inbox must be a valid absolute path.'
}

$resolvedInbox = [IO.Path]::GetFullPath($Inbox)
if ($resolvedInbox -eq [IO.Path]::GetPathRoot($resolvedInbox)) {
    throw 'Use a dedicated inbox folder, not a drive root.'
}

$resolvedPackage = [IO.Path]::GetFullPath($PackageRoot)
$serviceSourceRoot = Join-Path $resolvedPackage 'service'
$desktopSourceRoot = Join-Path $resolvedPackage 'desktop'
Assert-PackageDirectory $resolvedPackage 'The package root'
Assert-PackageDirectory $serviceSourceRoot 'The packaged service folder'
Assert-PackageDirectory $desktopSourceRoot 'The packaged desktop folder'

$serviceSource = Join-Path $serviceSourceRoot 'PdfManager.Service.exe'
$desktopSource = Join-Path $desktopSourceRoot 'PdfManager.Desktop.exe'
foreach ($path in @($serviceSource, $desktopSource)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Packaged executable is missing: $path" }
}

$installRoot = Join-Path $env:ProgramFiles 'PdfManager'
$serviceRoot = Join-Path $installRoot 'service'
$desktopRoot = Join-Path $installRoot 'desktop'
$installMarker = Join-Path $installRoot '.pdfmanager-install.json'
$settingsRoot = Join-Path $env:ProgramData 'PdfManager'
$settingsPath = Join-Path $settingsRoot 'settings.json'
$serviceTarget = Join-Path $serviceRoot 'PdfManager.Service.exe'
$desktopTarget = Join-Path $desktopRoot 'PdfManager.Desktop.exe'
$serviceName = 'PdfManager'
$taskName = 'PdfManager Tray'
$workspaceDirectories = @(
    @{ Path = (Join-Path $resolvedInbox '.pdfmanager'); Description = 'The product state directory' },
    @{ Path = (Join-Path $resolvedInbox 'Finalizados'); Description = 'The final PDF directory' },
    @{ Path = (Join-Path $resolvedInbox 'Procesados'); Description = 'The processed scan directory' }
)

if ((Test-ChildPath $resolvedInbox $installRoot) -or
    (Test-ChildPath $resolvedPackage $resolvedInbox) -or
    (Test-ChildPath $resolvedInbox $resolvedPackage)) {
    throw 'The inbox, package, and installed binaries must use separate directory trees.'
}

$operatorSid = Get-IdentitySid $Operator
if (Test-Path -LiteralPath $resolvedInbox) {
    if (-not $UseExistingProvisionedInbox) {
        throw 'Refusing to modify an existing inbox. Pre-provision a dedicated protected folder, then use -UseExistingProvisionedInbox.'
    }
    Assert-ProvisionedInbox $resolvedInbox $operatorSid
}
foreach ($directory in $workspaceDirectories) {
    if (Test-Path -LiteralPath $directory.Path) {
        Assert-ProtectedWorkspaceDirectory $directory.Path $directory.Description
    }
}

$existingInstall = Test-Path -LiteralPath $installRoot
if ($existingInstall) {
    Assert-RegularDirectory $installRoot 'The existing installation directory'
    if (-not (Test-Path -LiteralPath $installMarker -PathType Leaf)) {
        throw 'The installation directory is not owned by PDF Manager; refusing to modify it.'
    }
    $marker = Get-Content -LiteralPath $installMarker -Raw | ConvertFrom-Json
    if ($marker.Product -ne 'PdfManager' -or $marker.Version -ne 1) {
        throw 'The installation ownership marker is invalid; refusing to modify it.'
    }
    foreach ($directory in @($serviceRoot, $desktopRoot)) {
        if (Test-Path -LiteralPath $directory) {
            Assert-RegularDirectory $directory 'An existing installation subdirectory'
        }
    }
}

if (Test-Path -LiteralPath $settingsRoot) {
    Assert-ProtectedSystemDataDirectory $settingsRoot $operatorSid
}
if (Test-Path -LiteralPath $settingsPath -PathType Leaf) {
    if ((Get-Item -LiteralPath $settingsPath).Attributes -band [IO.FileAttributes]::ReparsePoint) {
        throw 'The settings file cannot be a reparse point.'
    }
    $existingSettings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
    if ([string]::IsNullOrWhiteSpace($existingSettings.Inbox) -or
        -not [string]::Equals([IO.Path]::GetFullPath($existingSettings.Inbox), $resolvedInbox, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'Existing PDF Manager settings belong to a different or invalid inbox; refusing to replace them.'
    }
}

$serviceExists = $null -ne (Get-Service -Name $serviceName -ErrorAction SilentlyContinue)
$taskExists = $null -ne (Get-ScheduledTask -TaskPath '\' -TaskName $taskName -ErrorAction SilentlyContinue)
if (($serviceExists -or $taskExists) -and -not $existingInstall) {
    throw 'A PDF Manager service or tray task exists without an owned installation; refusing to replace it.'
}

if (-not (Test-Path -LiteralPath $resolvedInbox) -and $PSCmdlet.ShouldProcess($resolvedInbox, 'Create dedicated scan inbox with restrictive access')) {
    New-DedicatedInbox $resolvedInbox $operatorSid
}
if ((Test-Path -LiteralPath $resolvedInbox) -and $UseExistingProvisionedInbox -and
    $PSCmdlet.ShouldProcess($resolvedInbox, 'Grant LocalService and the selected operator access without changing existing scanner rules')) {
    Grant-RequiredInboxAccess $resolvedInbox $operatorSid
}
foreach ($directory in $workspaceDirectories) {
    if (-not (Test-Path -LiteralPath $directory.Path) -and
        $PSCmdlet.ShouldProcess($directory.Path, 'Create protected PDF Manager workspace directory')) {
        New-ProtectedWorkspaceDirectory $directory.Path $operatorSid
    }
}

if ($PSCmdlet.ShouldProcess($installRoot, 'Install PDF Manager program files')) {
    New-Item -ItemType Directory -Force -Path $serviceRoot, $desktopRoot | Out-Null
    if (-not (Test-Path -LiteralPath $settingsRoot)) {
        New-SystemDataDirectory $settingsRoot $operatorSid
    }
    Copy-PackageDirectory $serviceSourceRoot $serviceRoot
    Copy-PackageDirectory $desktopSourceRoot $desktopRoot

    if (-not (Test-Path -LiteralPath $settingsPath -PathType Leaf)) {
        @{ Inbox = $resolvedInbox } | ConvertTo-Json | Set-Content -LiteralPath $settingsPath -Encoding utf8
    }
    $machineKey = [Microsoft.Win32.RegistryKey]::OpenBaseKey('LocalMachine', 'Registry64')
    try {
        $applicationKey = $machineKey.CreateSubKey('SOFTWARE\Myl\PDF Manager')
        try { $applicationKey.SetValue('OperatorSid', $operatorSid.Value, [Microsoft.Win32.RegistryValueKind]::String) }
        finally { $applicationKey.Dispose() }
    }
    finally { $machineKey.Dispose() }

    [pscustomobject]@{
        Product = 'PdfManager'
        Version = 1
        Files = @(Get-PackageFileList $resolvedPackage 'service') + @(Get-PackageFileList $resolvedPackage 'desktop')
    } | ConvertTo-Json -Depth 3 | Set-Content -LiteralPath $installMarker -Encoding utf8
}

if ($PSCmdlet.ShouldProcess($serviceName, 'Register automatic LocalService scan service')) {
    $serviceConfiguration = @{
        PathName = '"' + $serviceTarget + '"'
        StartMode = 'Automatic'
        StartName = 'NT AUTHORITY\LocalService'
    }
    if ($serviceExists) {
        $installedService = Get-CimInstance -ClassName Win32_Service -Filter "Name='PdfManager'"
        $result = Invoke-CimMethod -InputObject $installedService -MethodName Change -Arguments $serviceConfiguration
    }
    else {
        $serviceConfiguration.Name = $serviceName
        $serviceConfiguration.DisplayName = 'PDF Manager'
        $serviceConfiguration.ServiceType = [byte]16
        $serviceConfiguration.ErrorControl = [byte]1
        $result = Invoke-CimMethod -ClassName Win32_Service -MethodName Create -Arguments $serviceConfiguration
    }
    if ($result.ReturnValue -ne 0) { throw "Could not configure the PdfManager service (Windows error $($result.ReturnValue))." }
    & sc.exe description $serviceName 'Scans the dedicated PDF inbox and recovers interrupted publications.' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not describe the PdfManager service.' }
    & sc.exe failure $serviceName reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not configure PdfManager service recovery.' }
    if (-not [Diagnostics.EventLog]::SourceExists('PdfManager Service')) {
        [Diagnostics.EventLog]::CreateEventSource('PdfManager Service', 'Application')
    }
}

if ($PSCmdlet.ShouldProcess($taskName, 'Register the operator-only tray application at interactive logon')) {
    $taskAction = New-ScheduledTaskAction -Execute $desktopTarget -Argument '--tray'
    $taskTrigger = New-ScheduledTaskTrigger -AtLogOn -User $Operator
    $taskPrincipal = New-ScheduledTaskPrincipal -UserId $Operator -LogonType Interactive -RunLevel Limited
    $taskSettings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
    Register-ScheduledTask -TaskName $taskName -Action $taskAction -Trigger $taskTrigger -Principal $taskPrincipal -Settings $taskSettings -Force | Out-Null
}

if (-not $NoStart -and $PSCmdlet.ShouldProcess($serviceName, 'Start scan service')) {
    & sc.exe start $serviceName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not start the PdfManager service.' }
}
if (-not $NoStart -and $PSCmdlet.ShouldProcess($taskName, 'Start the tray application for the signed-in operator')) {
    Start-ScheduledTask -TaskName $taskName -TaskPath '\'
}
