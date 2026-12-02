[CmdletBinding(SupportsShouldProcess)]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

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

function Remove-EmptyDirectory([string]$Path) {
    if ((Test-Path -LiteralPath $Path) -and -not (Get-ChildItem -LiteralPath $Path -Force | Select-Object -First 1)) {
        Remove-Item -LiteralPath $Path -Force
    }
}

$serviceName = 'PdfManager'
$taskName = 'PdfManager Tray'
$installRoot = Join-Path $env:ProgramFiles 'PdfManager'
$installMarker = Join-Path $installRoot '.pdfmanager-install.json'
$settingsPath = Join-Path (Join-Path $env:ProgramData 'PdfManager') 'settings.json'

if (-not (Test-Path -LiteralPath $installRoot) -or -not (Test-Path -LiteralPath $installMarker -PathType Leaf)) {
    throw 'No owned PDF Manager installation was found; no service, task, or files were changed.'
}

Assert-RegularDirectory $installRoot 'The installation directory'
$marker = Get-Content -LiteralPath $installMarker -Raw | ConvertFrom-Json
if ($marker.Product -ne 'PdfManager' -or $marker.Version -ne 1 -or $null -eq $marker.Files) {
    throw 'The installation ownership marker is invalid; no files were changed.'
}

if (Test-Path -LiteralPath $settingsPath -PathType Leaf) {
    $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
    if (-not [string]::IsNullOrWhiteSpace($settings.Inbox) -and
        (Test-ChildPath ([IO.Path]::GetFullPath($settings.Inbox)) $installRoot)) {
        throw 'The configured inbox is under the installation tree; refusing to remove any files.'
    }
}

foreach ($folder in @('service', 'desktop')) {
    $directory = Join-Path $installRoot $folder
    if (Test-Path -LiteralPath $directory) { Assert-RegularDirectory $directory "The $folder directory" }
}

if ($PSCmdlet.ShouldProcess($taskName, 'Remove operator tray task')) {
    & schtasks.exe /Delete /TN $taskName /F 2>$null | Out-Null
}

if ($PSCmdlet.ShouldProcess($serviceName, 'Stop and remove scan service')) {
    & sc.exe stop $serviceName 2>$null | Out-Null
    & sc.exe delete $serviceName 2>$null | Out-Null
    if ([Diagnostics.EventLog]::SourceExists('PdfManager Service')) {
        [Diagnostics.EventLog]::DeleteEventSource('PdfManager Service')
    }
}

foreach ($relativePath in $marker.Files) {
    if ([string]::IsNullOrWhiteSpace($relativePath) -or
        $relativePath.Contains('..') -or
        [IO.Path]::IsPathRooted($relativePath)) {
        throw 'The installation ownership marker contains an unsafe file path.'
    }

    $target = Join-Path $installRoot $relativePath
    if (Test-Path -LiteralPath $target -PathType Leaf) {
        Remove-Item -LiteralPath $target -Force
    }
}

foreach ($folder in @('service', 'desktop')) {
    Remove-EmptyDirectory (Join-Path $installRoot $folder)
}
Remove-Item -LiteralPath $installMarker -Force
Remove-EmptyDirectory $installRoot

Write-Output 'PDF Manager service and tray task were removed. The inbox, Finalizados, Procesados, .pdfmanager, and settings were left in place.'
