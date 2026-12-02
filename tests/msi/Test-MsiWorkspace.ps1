[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$source = Join-Path $repoRoot 'scripts\msi\MsiSupport.cs'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw "Missing .NET Framework compiler: $compiler"
}
$sourceText = Get-Content -LiteralPath $source -Raw
if ($sourceText -match 'Directory\.SetAccessControl') {
    throw 'MsiSupport must not rewrite ACLs on existing folders.'
}
if ($sourceText -notmatch 'OpenPinnedDirectory\(inbox\)' -or
    $sourceText -notmatch 'FileFlagOpenReparsePoint' -or
    $sourceText -notmatch 'Directory\.CreateDirectory\(path, securityForNewDirectory\)') {
    throw 'MsiSupport no longer contains the required pinned-directory and protected-create safeguards.'
}

$scratch = Join-Path ([IO.Path]::GetTempPath()) ('PdfManager-MsiSupport-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
try {
    $output = Join-Path $scratch 'MsiSupport.exe'
    & $compiler /nologo /utf8output /codepage:65001 /target:winexe /platform:x64 /out:$output $source
    if ($LASTEXITCODE -ne 0) { throw 'MsiSupport compilation failed.' }

    $currentSid = [Security.Principal.WindowsIdentity]::GetCurrent().User.Value
    $invalidMode = Start-Process -FilePath $output -ArgumentList @('invalid', $currentSid) -Wait -PassThru
    if ($invalidMode.ExitCode -eq 0) { throw 'Invalid mode unexpectedly succeeded.' }

    $invalidSid = Start-Process -FilePath $output -ArgumentList @('provision', 'not-a-sid') -Wait -PassThru
    if ($invalidSid.ExitCode -eq 0) { throw 'Invalid SID unexpectedly succeeded.' }

    Write-Host 'MsiSupport compile and invalid-argument checks passed without provisioning any directory.'
}
finally {
    Remove-Item -LiteralPath $scratch -Recurse -Force -ErrorAction SilentlyContinue
}
