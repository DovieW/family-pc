#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Computer)
. "$PSScriptRoot\Common.ps1"
Assert-FamilyPCMachine $Computer
$device = Get-Content "$root\device.json" -Encoding UTF8 -Raw | ConvertFrom-Json
if ($device.enforce) { throw 'Switch to preview before restoring browser policies.' }
foreach ($child in $device.children) {
    $hive = "Registry::HKEY_USERS\$($child.sid)"
    if (-not (Test-Path -LiteralPath $hive)) {
        Write-Warning "Sign in as $($child.name), then switch users and retry while their profile is loaded."
        continue
    }
    foreach ($browser in @('Microsoft\Edge','Google\Chrome')) {
        $path = "$hive\Software\Policies\$browser"
        if ((Get-ItemProperty -LiteralPath $path -Name FamilyPCManaged -ErrorAction SilentlyContinue).FamilyPCManaged -ne 1) { continue }
        if ($PSCmdlet.ShouldProcess("$browser for $($child.name)", 'Remove the two Family PC managed URL lists')) {
            foreach ($list in @('URLBlocklist','URLAllowlist')) {
                $key = "$path\$list"
                if (Test-Path -LiteralPath $key) { Remove-Item -LiteralPath $key -Recurse }
            }
            Remove-ItemProperty -LiteralPath $path -Name FamilyPCManaged
        }
    }
}
