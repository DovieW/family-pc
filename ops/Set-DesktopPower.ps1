#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Computer, [switch]$Restore)
. "$PSScriptRoot\Common.ps1"
Assert-FamilyPCMachine $Computer
$backup = Join-Path $root 'original-power.json'
$scheme = [regex]::Match((& powercfg.exe /getactivescheme | Out-String),'[a-fA-F0-9-]{36}').Value
if (-not $scheme -or -not (Test-Path "$root\device.json")) { throw 'Enroll the PC and confirm its power scheme first.' }
if ($Restore) {
    $old = Get-Content $backup -Raw | ConvertFrom-Json
    if ($old.scheme -ne $scheme) { throw 'Select the original power plan first.' }
    $standby = [int]$old.standby
    $hibernate = [int]$old.hibernate
} else {
    function Get-ACSeconds([string]$Setting) {
        $values = [regex]::Matches((& powercfg.exe /query $scheme SUB_SLEEP $Setting | Out-String),'0x[0-9a-fA-F]{8}')
        if ($values.Count -lt 2) { throw 'Cannot determine the original AC timeout.' }
        return [Convert]::ToInt32($values[$values.Count-2].Value,16)
    }
    $snapshot = [ordered]@{ scheme=$scheme; standby=(Get-ACSeconds STANDBYIDLE); hibernate=(Get-ACSeconds HIBERNATEIDLE) }
    $standby = 0
    $hibernate = 0
}
if ($PSCmdlet.ShouldProcess($Computer,"Set AC sleep to $standby seconds and hibernation to $hibernate seconds (zero disables the timer)")) {
    if (-not $Restore -and -not (Test-Path $backup)) { $snapshot | ConvertTo-Json | Set-Content $backup -Encoding ASCII }
    Invoke-FamilyNative powercfg.exe @('/setacvalueindex',$scheme,'SUB_SLEEP','STANDBYIDLE',"$standby")
    Invoke-FamilyNative powercfg.exe @('/setacvalueindex',$scheme,'SUB_SLEEP','HIBERNATEIDLE',"$hibernate")
    Invoke-FamilyNative powercfg.exe @('/setactive',$scheme)
}
