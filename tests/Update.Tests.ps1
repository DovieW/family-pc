# Runs the same activation and recovery logic with an in-memory service adapter.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../ops/Release.ps1"
$script:events = @()
function Stop-FamilyPCServices { $script:events += 'stop' }
function Start-FamilyPCServices {
    $script:events += 'start'
    if ($script:simulateFailure) {
        $script:simulateFailure=$false
        throw 'dashboard did not listen'
    }
}
function Set-FamilyPCRelease([string]$Release) { $script:events += $Release }
$script:simulateFailure = $false
Switch-FamilyPCRelease -Next new -Previous old
if (($script:events -join ',') -ne 'stop,new,start') { throw 'Unexpected activation sequence' }
$script:events = @()
$script:simulateFailure = $true
try {
    Switch-FamilyPCRelease -Next new -Previous old
    throw 'An unhealthy update was accepted'
} catch {
    if ($_.Exception.Message -notlike 'Restored prior release*') { throw }
}
if (($script:events -join ',') -ne 'stop,new,start,stop,old,start') { throw 'Unexpected recovery sequence' }
Write-Host 'PASS activation and recovery after simulated dashboard failure'
$script:events = @()
Restore-FamilyPCRelease old
if (($script:events -join ',') -ne 'stop,old,start') { throw 'Interrupted activation could not recover.' }
& {
    $data = $env:ProgramData
    $apps = $env:ProgramFiles
    $directory = Join-Path ([IO.Path]::GetTempPath()) ([Guid]::NewGuid().ToString('N'))
    [void][IO.Directory]::CreateDirectory($directory)
    try {
        $env:ProgramData = $directory
        $env:ProgramFiles = $directory
        . "$PSScriptRoot/../ops/Common.ps1"
        $path = Join-Path $directory 'pointer'
        Save-FamilyPCText $path "v1"
        Save-FamilyPCText $path "v2"
        if ([IO.File]::ReadAllText($path) -ne 'v2' -or [IO.Directory]::GetFiles($directory).Length -ne 1) {
            throw 'Release pointer replacement was not atomic.'
        }
        $version = Join-Path $program ([Guid]::NewGuid().ToString('N'))
        [void][IO.Directory]::CreateDirectory($version)
        Confirm-FamilyPCRelease $version
        try { Confirm-FamilyPCRelease $directory; throw 'Accepted arbitrary path.' }
        catch { if ($_.Exception.Message -notlike 'Unexpected release path*') { throw } }
    } finally {
        $env:ProgramData = $data
        $env:ProgramFiles = $apps
        [IO.Directory]::Delete($directory,$true)
    }
}
Write-Host 'PASS interrupted update recovery, release pointer replacement and protected paths'
