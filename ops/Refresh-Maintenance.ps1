#Requires -RunAsAdministrator
#Requires -Version 5.1
# Called by the newly healthy worker, after the old supervisor has finished
# the transaction. This operates only on Family PC's own update service.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Computer)
. "$PSScriptRoot\Common.ps1"
Assert-FamilyPCMachine $Computer
function Set-UpdateHost([string]$Folder) {
    Confirm-FamilyPCRelease $Folder
    $exe = Join-Path $Folder 'FamilyPC.exe'
    if (-not [IO.File]::Exists($exe)) { throw 'Missing recovery executable.' }
    $svc = Get-CimInstance Win32_Service -Filter "Name='FamilyPCMaintenance'"
    $command = '"{0}" care "{1}"' -f $exe,$root
    $change = Invoke-CimMethod -InputObject $svc -MethodName Change -Arguments @{PathName=$command}
    if ($change.ReturnValue -ne 0) { throw 'Could not set the update service command.' }
    Stop-Service $care
    (Get-Service $care).WaitForStatus('Stopped',[timespan]::FromSeconds(40))
    Start-Service $care
    (Get-Service $care).WaitForStatus('Running',[timespan]::FromSeconds(40))
    $active = Get-CimInstance Win32_Service -Filter "Name='FamilyPCMaintenance'"
    if ($active.State -ne 'Running' -or (Get-Process -Id $active.ProcessId).Path -ine $exe) {
        throw 'Incorrect update service version.'
    }
    Save-FamilyPCText "$root\supervisor.txt" $Folder
}
$gate = [IO.File]::Open("$root\activation.lock",'OpenOrCreate','ReadWrite','None')
try {
    if (Test-Path "$root\activation.json") { return }
    $current = (Get-Content "$root\current.txt" -Raw -Encoding UTF8).Trim()
    $previous = (Get-Content "$root\supervisor.txt" -Raw -Encoding UTF8).Trim()
    if ($current -ieq $previous -or $current -ine (Split-Path -Parent $PSScriptRoot)) { return }
    Confirm-FamilyPCRelease $current
    Confirm-FamilyPCRelease $previous
    if ((Get-Service $care).StartType -ne 'Automatic') { return }
    try { Set-UpdateHost $current }
    catch {
        Set-UpdateHost $previous
        throw 'Restored the previous update supervisor.'
    }
} finally { $gate.Dispose() }
