#Requires -Version 7.2
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
function Invoke-Dotnet {
    & dotnet @args | Out-Host
    if ($LASTEXITCODE) { throw "dotnet failed with exit code $LASTEXITCODE" }
}
$base = Join-Path (Get-Location) 'artifacts'
[void](New-Item -ItemType Directory -Force $base)
$work = Join-Path $base ([Guid]::NewGuid().ToString('N'))
$release = Join-Path $work 'release'
[void](New-Item -ItemType Directory -Force $release)
& "$PSScriptRoot/../tests/Policy.Tests.ps1"
& "$PSScriptRoot/../tests/Update.Tests.ps1"
& "$PSScriptRoot/../tests/Chrome.Tests.ps1"
Invoke-Dotnet restore --locked-mode
Invoke-Dotnet build -c Release --no-restore
Invoke-Dotnet run --project tests/Checks -c Release --no-build
Invoke-Dotnet publish src/FamilyPC -r win-x64 -c Release --self-contained '-p:DebugType=None' '--no-restore' -o "$release/app"
Invoke-Dotnet publish src/FamilyCompanion -r win-x64 -c Release --self-contained '-p:DebugType=None' '--no-restore' -o "$release/app"
Copy-Item 'docs/windows.md' $release
Copy-Item 'docs/chrome.md' $release
Copy-Item 'docs/settings.md' $release
Copy-Item 'docs/pilot.md' $release
Copy-Item 'docs/family.md' $release
Copy-Item 'ops/*.ps1' $release -Exclude Build.ps1
$zip = Join-Path $work 'FamilyPC-win-x64.zip'
[System.IO.Compression.ZipFile]::CreateFromDirectory($release,$zip)
# Check the same self-contained package and temporary verification path as the Python builder.
try {
    Invoke-Dotnet tests/Checks/bin/Release/net10.0/Checks.dll check-package $zip
} catch {
    Remove-Item -LiteralPath $zip -Force
    throw
}
$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
Set-Content -Encoding ascii -Path "$zip.sha256" -Value "$hash  FamilyPC-win-x64.zip"
[ordered]@{ archive=$zip; sha256=$hash; size=(Get-Item $zip).Length } | ConvertTo-Json
