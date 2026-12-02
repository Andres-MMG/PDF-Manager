[CmdletBinding()]
param(
    [ValidatePattern('^10\.0\.[0-9]+$')]
    [string]$RuntimeVersion
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$release = Join-Path $root ('artifacts\release-' + [Guid]::NewGuid().ToString('N'))
$package = Join-Path $release 'PdfManager'
$compiler = Join-Path ([Environment]::GetFolderPath('Windows')) 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'Build on 64-bit Windows with the .NET Framework C# compiler and the .NET 10 SDK.'
}
$runtimeArgs = @()
if ($RuntimeVersion) {
    $runtimeTargets = Join-Path $PSScriptRoot 'setup\RuntimeVersion.targets'
    $runtimeArgs = @("-p:CustomAfterMicrosoftCommonTargets=$runtimeTargets", "-p:InstallerRuntimeVersion=$RuntimeVersion")
}
foreach ($component in 'Service', 'Desktop') {
    $project = Join-Path $root "src\PdfManager.$component\PdfManager.$component.csproj"
    $target = Join-Path $package $component.ToLowerInvariant()
    dotnet publish $project --configuration Release --runtime win-x64 --self-contained true --output $target @runtimeArgs
    if ($LASTEXITCODE -ne 0) { throw "Publishing $component failed." }
    if (-not (Test-Path -LiteralPath (Join-Path $target 'coreclr.dll') -PathType Leaf)) {
        throw "$component is missing its private .NET runtime."
    }
}
& (Join-Path $PSScriptRoot 'setup\Copy-OcrRuntime.ps1') -DesktopDirectory (Join-Path $package 'desktop')
$setup = Join-Path $package 'Setup.exe'
$manifest = Join-Path $PSScriptRoot 'setup\app.manifest'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ "/out:$setup" "/win32manifest:$manifest" /r:System.Windows.Forms.dll /r:System.Drawing.dll (Join-Path $PSScriptRoot 'setup\Setup.cs')
if ($LASTEXITCODE -ne 0) { throw 'Building the Windows setup launcher failed.' }

$samples = New-Item -ItemType Directory -Path (Join-Path $package 'samples')
foreach ($name in 'Muestra-Nombre.pdf', 'Muestra-Nombre (1).pdf') {
    Copy-Item -LiteralPath (Join-Path (Join-Path $root 'samples') $name) -Destination $samples.FullName
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install.ps1'), (Join-Path $PSScriptRoot 'Uninstall.ps1') -Destination $package
Copy-Item -LiteralPath (Join-Path $root 'README.md'), (Join-Path $root 'README.en.md') -Destination $package
# Keep language links valid at both the legacy guide location and the README's docs path.
$packageDocs = New-Item -ItemType Directory -Path (Join-Path $package 'docs')
foreach ($name in 'installation.md', 'installation.en.md') {
    $guide = Join-Path (Join-Path $root 'docs') $name
    Copy-Item -LiteralPath $guide -Destination $package
    Copy-Item -LiteralPath $guide -Destination $packageDocs.FullName
}
Copy-Item -LiteralPath (Join-Path $root 'docs\licenses') -Destination $package -Recurse
$runtimeConfig = Get-Content -LiteralPath (Join-Path $package 'desktop\PdfManager.Desktop.runtimeconfig.json') -Raw | ConvertFrom-Json
$assets = Get-Content -LiteralPath (Join-Path $root 'src\PdfManager.Desktop\obj\project.assets.json') -Raw | ConvertFrom-Json
foreach ($framework in $runtimeConfig.runtimeOptions.includedFrameworks) {
    $packName = $framework.name + '.Runtime.win-x64'
    $candidates = @(
        foreach ($folder in $assets.packageFolders.PSObject.Properties.Name) {
            Join-Path (Join-Path $folder $packName.ToLowerInvariant()) $framework.version
        }
        Join-Path (Join-Path (Join-Path (Split-Path (Get-Command dotnet.exe).Source) 'packs') $packName) $framework.version
    )
    $pack = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
    if (-not $pack) { throw "Cannot locate the runtime notices for $packName $($framework.version)." }
    $notices = Get-ChildItem -LiteralPath $pack -File | Where-Object { $_.Name -match '^(LICENSE(\.TXT)?|THIRD-PARTY-NOTICES\.TXT)$' }
    if (-not $notices) { throw "No license file was found for $packName." }
    foreach ($notice in $notices) {
        Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $package ('licenses\' + $framework.name + '-' + $notice.Name))
    }
}
$archive = Join-Path $release 'PdfManager-win-x64.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($package, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
Write-Output $archive
