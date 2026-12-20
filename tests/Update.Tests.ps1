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
