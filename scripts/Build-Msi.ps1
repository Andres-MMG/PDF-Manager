[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$PackageRoot,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$OutputPath,
    [string]$WixPath,
    [string]$UiExtension,
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$ProductVersion = '1.0.2'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
function Resolve-Executable([string]$Candidate) {
    if ($Candidate) {
        $item = Get-Item -LiteralPath $Candidate -ErrorAction Stop
        if ($item.PSIsContainer) { $Candidate = Join-Path $item.FullName 'wix.exe' }
        if (-not (Test-Path -LiteralPath $Candidate -PathType Leaf)) { throw "WiX was not found: $Candidate" }
        return (Resolve-Path -LiteralPath $Candidate).Path
    }
    $command = Get-Command wix.exe -ErrorAction SilentlyContinue
    if (-not $command) { throw 'WiX 4.0.6 is required. Supply -WixPath with the path to wix.exe.' }
    return $command.Source
}
function ConvertTo-WixEscaped([string]$Value) {
    return [Security.SecurityElement]::Escape($Value)
}
function New-PayloadFragment([string]$Root, [string]$Path) {
    $groups = @(
        @{ Source = 'service'; Directory = 'ServiceFolder'; Exclude = @('PdfManager.Service.exe') },
        @{ Source = 'desktop'; Directory = 'DesktopPayloadFolder'; Exclude = @('PdfManager.Desktop.exe') },
        @{ Source = 'licenses'; Directory = 'LicensesFolder'; Exclude = @() }
    )
    $nodes = @{}
    foreach ($group in $groups) {
        $nodes[$group.Source + '|'] = [pscustomobject]@{ Id = $group.Directory; Name = $null; Children = @{}; Files = [Collections.Generic.List[object]]::new() }
    }
    $number = 0
    foreach ($group in $groups) {
        $folder = Join-Path $Root $group.Source
        if (-not (Test-Path -LiteralPath $folder -PathType Container)) { continue }
        Get-ChildItem -LiteralPath $folder -File -Recurse -Force | Sort-Object FullName | ForEach-Object {
            $relative = $_.FullName.Substring($Root.Length).TrimStart('\', '/')
            if ($_.Extension -eq '.pdb' -or $group.Exclude -contains $_.Name) { return }
            $number++
            $relativeInGroup = $_.FullName.Substring($folder.Length).TrimStart('\', '/')
            $parts = $relativeInGroup -split '[\\/]'
            $directoryParts = @($parts | Select-Object -First ([Math]::Max(0, $parts.Count - 1)))
            $node = $nodes[$group.Source + '|']
            $pathKey = ''
            foreach ($part in $directoryParts) {
                if ([string]::IsNullOrWhiteSpace($part)) { continue }
                $pathKey = if ($pathKey) { $pathKey + '\' + $part } else { $part }
                $key = $group.Source + '|' + $pathKey
                if (-not $nodes.ContainsKey($key)) {
                    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($key))).Substring(0, 16)
                    $child = [pscustomobject]@{ Id = 'PayloadDirectory' + $hash; Name = $part; Children = @{}; Files = [Collections.Generic.List[object]]::new() }
                    $node.Children[$part] = $child
                    $nodes[$key] = $child
                }
                $node = $nodes[$key]
            }
            [void]$node.Files.Add([pscustomobject]@{ ComponentId = ('PayloadComponent{0:D4}' -f $number); FileId = ('PayloadFile{0:D4}' -f $number); Source = ('!(bindpath.PackageRoot)\' + $relative) })
        }
    }
    if ($number -eq 0) { throw 'The package payload contains no installable files.' }
    $lines = [Collections.Generic.List[string]]::new()
    [void]$lines.Add('<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment>')
    function Write-PayloadNode($Node, [string]$Indent) {
        foreach ($file in $Node.Files) {
            $source = ConvertTo-WixEscaped $file.Source
            [void]$lines.Add(("{0}<Component Id=`"{1}`" Bitness=`"always64`"><File Id=`"{2}`" Source=`"{3}`" KeyPath=`"yes`" /></Component>" -f $Indent, $file.ComponentId, $file.FileId, $source))
        }
        foreach ($child in ($Node.Children.Values | Sort-Object Name)) {
            [void]$lines.Add(("{0}<Directory Id=`"{1}`" Name=`"{2}`">" -f $Indent, $child.Id, (ConvertTo-WixEscaped $child.Name)))
            Write-PayloadNode $child ($Indent + '  ')
            [void]$lines.Add($Indent + '</Directory>')
        }
    }
    foreach ($group in $groups) {
        $rootNode = $nodes[$group.Source + '|']
        if ($rootNode.Files.Count -eq 0 -and $rootNode.Children.Count -eq 0) { continue }
        [void]$lines.Add(('  <DirectoryRef Id="{0}">' -f $rootNode.Id))
        Write-PayloadNode $rootNode '    '
        [void]$lines.Add('  </DirectoryRef>')
    }
    [void]$lines.Add('  <ComponentGroup Id="GeneratedPayload">')
    for ($index = 1; $index -le $number; $index++) { [void]$lines.Add(('    <ComponentRef Id="PayloadComponent{0:D4}" />' -f $index)) }
    [void]$lines.Add('</ComponentGroup></Fragment></Wix>')
    [IO.File]::WriteAllLines($Path, $lines, [Text.UTF8Encoding]::new($false))
}
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$sourceRoot = (Resolve-Path -LiteralPath $PackageRoot -ErrorAction Stop).Path
foreach ($folder in 'service', 'desktop') { if (-not (Test-Path -LiteralPath (Join-Path $sourceRoot $folder) -PathType Container)) { throw "PackageRoot must contain '$folder'." } }
foreach ($executable in 'service\PdfManager.Service.exe', 'desktop\PdfManager.Desktop.exe') { if (-not (Test-Path -LiteralPath (Join-Path $sourceRoot $executable) -PathType Leaf)) { throw "PackageRoot is missing $executable." } }
$wix = Resolve-Executable $WixPath
$defaultUiExtension = Join-Path $repositoryRoot '.work\wix-ui-4.0.6\pkg\wixext4\WixToolset.UI.wixext.dll'
if (-not $UiExtension -and (Test-Path -LiteralPath $defaultUiExtension -PathType Leaf)) { $UiExtension = $defaultUiExtension }
if (-not $UiExtension -or -not (Test-Path -LiteralPath $UiExtension -PathType Leaf)) {
    throw 'WixToolset.UI.wixext.dll is required for the standard error and FilesInUse dialogs. Supply -UiExtension.'
}
$UiExtension = (Resolve-Path -LiteralPath $UiExtension).Path
$compiler = Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) { throw 'The .NET Framework x64 compiler is required to build MsiSupport.exe.' }
$helperSource = Join-Path $repositoryRoot 'scripts\msi\MsiSupport.cs'
if (-not (Test-Path -LiteralPath $helperSource -PathType Leaf)) { throw "Missing installer helper source: $helperSource" }
$output = [IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $output) | Out-Null
$workRoot = Join-Path $repositoryRoot ('.work\msi-' + [Guid]::NewGuid().ToString('N'))
try {
    New-Item -ItemType Directory -Force -Path $workRoot | Out-Null
    $helper = Join-Path $workRoot 'MsiSupport.exe'
    & $compiler /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /utf8output "/out:$helper" /r:System.Windows.Forms.dll /r:System.Drawing.dll $helperSource
    if ($LASTEXITCODE -ne 0) { throw 'Compiling MsiSupport.exe failed.' }
    $source = Join-Path $repositoryRoot 'scripts\msi\PdfManager.wxs'
    $payloadFragment = Join-Path $workRoot 'Payload.wxs'
    New-PayloadFragment $sourceRoot $payloadFragment
    $wixArguments = @('build', $source, $payloadFragment, '-arch', 'x64', '-bindpath', "PackageRoot=$sourceRoot", '-bindpath', "HelperRoot=$workRoot", '-d', "ProductVersion=$ProductVersion", '-pdbtype', 'none', '-o', $output)
    $wixArguments += @('-ext', $UiExtension, '-culture', 'es-ES')
    & $wix @wixArguments
    if ($LASTEXITCODE -ne 0) { throw 'WiX failed to build the MSI.' }
    if (-not (Test-Path -LiteralPath $output -PathType Leaf)) { throw 'WiX completed without producing the MSI.' }
    Write-Output $output
}
finally {
    $workPrefix = [IO.Path]::GetFullPath((Join-Path $repositoryRoot '.work\msi-'))
    $resolvedWorkRoot = [IO.Path]::GetFullPath($workRoot)
    if ((Test-Path -LiteralPath $workRoot) -and $resolvedWorkRoot.StartsWith($workPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        Remove-Item -LiteralPath $workRoot -Recurse -Force
    }
}
