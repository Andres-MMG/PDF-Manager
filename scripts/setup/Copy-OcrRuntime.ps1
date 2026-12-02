[CmdletBinding()]
param([Parameter(Mandatory)][string]$DesktopDirectory)

$ErrorActionPreference = 'Stop'
$desktop = (Resolve-Path -LiteralPath $DesktopDirectory).Path
foreach ($file in 'PdfManager.Desktop.exe', 'Tesseract.dll', 'x64\leptonica-1.82.0.dll', 'x64\tesseract50.dll', 'OcrModels\spa.traineddata') {
    if (-not (Test-Path -LiteralPath (Join-Path $desktop $file) -PathType Leaf)) {
        throw "Missing published OCR component: $file"
    }
}

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) {
    throw 'Packaging OCR requires Visual Studio Build Tools with the x64 C++ redistributable files.'
}
$candidates = & $vswhere -all -prerelease -products '*' -find 'VC\Redist\MSVC\**\x64\Microsoft.VC*.CRT\msvcp140.dll'
$runtime = $candidates | Where-Object { $_ -match '\\MSVC\\[\d.]+\\x64\\' } |
    ForEach-Object { Get-Item -LiteralPath $_ } |
    Sort-Object { $_.VersionInfo.FileVersionRaw } -Descending | Select-Object -First 1
if (-not $runtime) { throw 'Install the x64 C++ redistributable build component in Visual Studio before packaging OCR.' }

# Windows resolves native dependencies beside the desktop executable.
foreach ($name in 'msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll') {
    Copy-Item -LiteralPath (Join-Path $runtime.DirectoryName $name) -Destination $desktop -Force
}
