#Requires -Version 5.1
#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Computer,
      [ValidateSet('List','Create','Verify','Restore')][string]$Action='List',
      [string]$Snapshot,[switch]$IncludeSettings,[switch]$ReplaceHistory)
. "$PSScriptRoot\Common.ps1"
Assert-FamilyPCMachine $Computer
$guard=[IO.File]::Open("$root\activation.lock",'OpenOrCreate','ReadWrite','None')
try {
    if (Test-Path "$root\activation.json") { throw 'Wait for release recovery.' }
    $release=[IO.File]::ReadAllText("$root\current.txt").Trim()
    Confirm-FamilyPCRelease $release
    if ($Action -in 'List','Create') {
        if ($Action -eq 'List' -or $PSCmdlet.ShouldProcess($Computer,'Create an encrypted snapshot')) {
            Invoke-FamilyNative "$release\FamilyPC.exe" @('backup',$root,$Action.ToLowerInvariant())
        }
        return
    }
    if ($Snapshot -cnotmatch '^\d{8}-\d{6}-[a-f0-9]{32}$') { throw 'Choose one of the snapshot IDs from List.' }
    Invoke-FamilyNative "$release\FamilyPC.exe" @('backup',$root,'verify',$Snapshot)
    if ($Action -eq 'Verify') { return }
    if (-not $ReplaceHistory) { throw 'Restore replaces current usage and requests. Review the snapshot, then supply -ReplaceHistory.' }
    $scope=if ($IncludeSettings) { 'history-and-settings' } else { 'history' }
    if ($PSCmdlet.ShouldProcess($Computer,"Restore $scope from $Snapshot and restart the dashboard and worker")) {
        try {
            Stop-FamilyPCServices
            Invoke-FamilyNative "$release\FamilyPC.exe" @('backup',$root,'restore',$Snapshot,$scope,'--replace-history')
        } finally { Start-FamilyPCServices }
    }
} finally { $guard.Dispose() }
