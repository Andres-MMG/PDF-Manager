[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Msi,
    [Parameter(Mandatory)][string]$PackageRoot
)

$ErrorActionPreference = 'Stop'
$msiPath = (Resolve-Path -LiteralPath $Msi).Path
$reference = (Resolve-Path -LiteralPath $PackageRoot).Path
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('PdfManager-MsiTest-' + [Guid]::NewGuid().ToString('N'))
$image = Join-Path $scratch 'image'
$log = Join-Path $scratch 'extract.log'
New-Item -Path $scratch -ItemType Directory | Out-Null

# Administrative installation extracts the actual cabinet without registering the product.
$extract = Start-Process msiexec.exe -ArgumentList ('/a "{0}" TARGETDIR="{1}" /qn /norestart /L*v "{2}"' -f $msiPath, $image, $log) -WindowStyle Hidden -PassThru -Wait
if ($extract.ExitCode -ne 0) { throw "MSI administrative extraction failed ($($extract.ExitCode)). Log: $log" }
$services = @(Get-ChildItem -LiteralPath $image -Recurse -File -Filter PdfManager.Service.exe)
if ($services.Count -ne 1) { throw 'Expected exactly one packaged service executable.' }
$product = $services[0].Directory.Parent.FullName
$count = 0
foreach ($folder in 'service', 'desktop', 'licenses') {
    $expected = Get-ChildItem -LiteralPath (Join-Path $reference $folder) -File -Recurse |
        Where-Object Extension -ne '.pdb'
    foreach ($file in $expected) {
        $relative = $file.FullName.Substring($reference.Length).TrimStart('\')
        $installed = Join-Path $product $relative
        if ((Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
            throw "Cabinet content differs: $relative"
        }
        $count++
    }
}
if (-not (Test-Path -LiteralPath (Join-Path $product 'MsiSupport.exe') -PathType Leaf)) {
    throw 'Missing MSI workspace and tray helper.'
}

$inbox = New-Item -Path (Join-Path $scratch 'synthetic-scans') -ItemType Directory
foreach ($name in 'Muestra-Nombre.pdf','Muestra-Nombre (1).pdf') {
    Copy-Item -LiteralPath (Join-Path $reference "samples\$name") -Destination $inbox.FullName
    [IO.File]::SetLastWriteTimeUtc((Join-Path $inbox.FullName $name), [DateTime]::UtcNow.AddMinutes(-1))
}
& $services[0].FullName --once --inbox $inbox.FullName
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath (Join-Path $inbox.FullName '.pdfmanager\inbox.db'))) {
    throw "Packaged service failed to index synthetic scans. Test folder: $scratch"
}
Write-Output "$count reference files matched the administrative image. Packaged service ran. Test folder: $scratch"
