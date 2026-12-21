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
        if ($browser -eq 'Google\Chrome' -and (Test-Path -LiteralPath $path)) {
            $values = Get-ItemProperty -LiteralPath $path
            if ($values.FamilyPCManagedGuest -eq 1 -and
                $PSCmdlet.ShouldProcess("Chrome for $($child.name)", 'Remove Family PC Guest restriction')) {
                if ($values.BrowserGuestModeEnabled -is [int] -and $values.BrowserGuestModeEnabled -eq 0) {
                    Remove-ItemProperty -LiteralPath $path -Name BrowserGuestModeEnabled
                }
                Remove-ItemProperty -LiteralPath $path -Name FamilyPCManagedGuest
            }
            if ($values.FamilyPCManagedIncognito -eq 1 -and
                $PSCmdlet.ShouldProcess("Chrome for $($child.name)", 'Remove Family PC Incognito restriction')) {
                if ($values.IncognitoModeAvailability -is [int] -and $values.IncognitoModeAvailability -eq 1) {
                    Remove-ItemProperty -LiteralPath $path -Name IncognitoModeAvailability
                }
                Remove-ItemProperty -LiteralPath $path -Name FamilyPCManagedIncognito
            }
        }
        if ((Get-ItemProperty -LiteralPath $path -Name FamilyPCManaged -ErrorAction SilentlyContinue).FamilyPCManaged -ne 1) { continue }
        if ($PSCmdlet.ShouldProcess("$browser for $($child.name)", 'Remove the two Family PC managed URL lists')) {
            $key = [Microsoft.Win32.Registry]::Users.OpenSubKey("$($child.sid)\Software\Policies\$browser",$true)
            if ($key) {
                try { Remove-FamilyPCBrowserLists $key }
                finally { $key.Dispose() }
            }
        }
    }
}
