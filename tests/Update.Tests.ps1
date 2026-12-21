# Runs the same activation and recovery logic with an in-memory service adapter.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../ops/Release.ps1"
$script:events = @()
function Stop-FamilyPCServices { $script:events += 'stop' }
$script:protection = @()
function Start-FamilyPCServices([switch]$VerifyProtection) {
    $script:protection += $VerifyProtection.IsPresent
    if ($script:rejectCandidate -and $VerifyProtection) { throw 'Candidate protection checks did not pass.' }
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
$script:rejectCandidate=$true
$script:protection=@()
$script:events=@()
try {
    Switch-FamilyPCRelease -Next new -Previous old
    throw 'Accepted a broken candidate.'
} catch {
    if ($_.Exception.Message -notlike 'Restored prior release*protection checks*') { throw }
}
if (($script:events -join ',') -ne 'stop,new,stop,old,start' -or ($script:protection -join ',') -ne 'True,False') {
    throw 'Did not restore the previous release after candidate protection failed.'
}
$script:protection=@()
Switch-FamilyPCRelease -Next old -Previous new -Rollback
if (($script:protection -join ',') -ne 'False') { throw 'Legacy rollback must not depend on a candidate report.' }
$script:rejectCandidate=$false
Write-Host 'PASS protection failures trigger rollback and legacy recovery stays available'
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
        $sample='{"releaseId":"new","processId":41,"revision":7,"sampleMs":80000,"ready":true,"pending":[]}'
        if (-not (Test-FamilyPCProtectionReport ($sample | ConvertFrom-Json) 'new' 41 7 78000 90000)) {
            throw 'Expected valid candidate receipt.'
        }
        foreach ($bad in @(@{releaseId='old'},@{processId=43},@{revision=8},@{sampleMs=77000},
                            @{sampleMs=96000},@{ready=$false},@{pending=@('internet controls')})) {
            $report=$sample | ConvertFrom-Json
            foreach ($entry in $bad.GetEnumerator()) { $report.($entry.Key)=$entry.Value }
            if (Test-FamilyPCProtectionReport $report 'new' 41 7 78000 90000) { throw 'Old or failed receipt was accepted.' }
        }
        Write-Host 'PASS release, process, policy, freshness and protection receipt checks'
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
