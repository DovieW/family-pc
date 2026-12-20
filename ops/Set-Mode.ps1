#Requires -RunAsAdministrator
#Requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Computer, [Parameter(Mandatory)][ValidateSet('Preview','Enforce')][string]$Mode)
. "$PSScriptRoot\Common.ps1"
Assert-FamilyPCMachine $Computer
$gate = [IO.File]::Open("$root\activation.lock",'OpenOrCreate','ReadWrite','None')
try {
    if (Test-Path -LiteralPath "$root\activation.json") { throw 'Wait for the previous update to recover.' }
    $source = "$root\device.json"
    $device = Get-Content $source -Encoding UTF8 -Raw | ConvertFrom-Json
    $release = (Get-Content "$root\current.txt" -Encoding UTF8 -Raw).Trim()
    Confirm-FamilyPCRelease $release
    $admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { $_.SID.Value })
    if ($Mode -eq 'Enforce') {
        foreach ($child in $device.children) {
            if ($admins -contains $child.sid -or -not (Get-LocalUser -SID $child.sid).Enabled) { throw 'Recheck the roster before enforcing.' }
        }
    }
    $device.enforce = ($Mode -eq 'Enforce')
    $device | ConvertTo-Json -Depth 8 | Set-Content "$source.new" -Encoding UTF8
    $replaced = $false
    try {
        Stop-FamilyPCServices
        [IO.File]::Replace("$source.new",$source,"$root\previous-device.json")
        $replaced = $true
        Invoke-FamilyNative "$release\FamilyPC.exe" @('validate',$root)
        Start-FamilyPCServices
    } catch {
        if ($replaced) {
            Stop-FamilyPCServices
            [IO.File]::Replace("$root\previous-device.json",$source,"$root\rejected-device.json")
        }
        Start-FamilyPCServices
        throw
    }
    if ($Mode -eq 'Preview') {
        Write-Warning 'Any previously written browser rules remain until Restore-Browsers.ps1 is run with that profile loaded.'
    }
} finally { $gate.Dispose() }
