function Restore-FamilyPCRelease([string]$Previous) {
    Stop-FamilyPCServices
    Set-FamilyPCRelease $Previous
    Start-FamilyPCServices
}
function Switch-FamilyPCRelease {
    param([Parameter(Mandatory)][string]$Next, [Parameter(Mandatory)][string]$Previous)
    if ($Next -eq $Previous) { throw 'No other release available.' }
    try {
        Stop-FamilyPCServices
        Set-FamilyPCRelease $Next
        Start-FamilyPCServices
    } catch {
        $problem = $_
        Restore-FamilyPCRelease $Previous
        throw "Restored prior release. $problem"
    }
}
