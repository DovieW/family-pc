#Requires -RunAsAdministrator
#Requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Computer, [switch]$Rollback)
. "$PSScriptRoot\Common.ps1"
Assert-FamilyPCMachine $Computer
$previous = (Get-Content "$root\current.txt" -Encoding UTF8 -Raw).Trim()
if ($Rollback) {
    $next = (Get-Content "$root\previous.txt" -Encoding UTF8 -Raw).Trim()
    if ((Split-Path -Parent $next) -ine $program) { throw 'Invalid rollback directory.' }
    Invoke-FamilyNative "$next\FamilyPC.exe" @('validate',$root)
} else {
    $next = Copy-FamilyPCRelease
}
. "$PSScriptRoot\Release.ps1"
Switch-FamilyPCRelease -Next $next -Previous $previous
Set-Content "$root\previous.txt" -Encoding UTF8 -Value $previous
[ordered]@{ status='running'; release=$next; prior=$previous; companion='Refreshes on next sign-in' } | ConvertTo-Json
