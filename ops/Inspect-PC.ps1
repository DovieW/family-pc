#Requires -RunAsAdministrator
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Computer, [switch]$IncludeSignInHardware)
$ErrorActionPreference = 'Stop'
if ($env:COMPUTERNAME -ine $Computer) { throw "Expected $Computer, found $env:COMPUTERNAME" }
$admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { $_.SID.Value })
$accounts = @(Get-LocalUser | Where-Object Enabled | ForEach-Object {
    [ordered]@{ name=$_.Name; sid=$_.SID.Value; administrator=($admins -contains $_.SID.Value) }
})
$tail = Join-Path $env:ProgramFiles 'Tailscale\tailscale.exe'
$ts = if (Test-Path $tail) { & $tail status --json | ConvertFrom-Json }
$private = @(Get-NetConnectionProfile | Where-Object NetworkCategory -eq Private | ForEach-Object {
    Get-NetIPAddress -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 | Select-Object InterfaceAlias,IPAddress,PrefixLength
})
$task = Get-ScheduledTask -TaskPath '\custom\' -TaskName 'Auto Restart NextDNS' -ErrorAction SilentlyContinue
# Enumerate present device descriptions only. Never open a camera or assume
# that an image device (which might be a scanner) supports Windows Hello.
$hardware = [ordered]@{ inventory='off'; cameras=@(); sensors=@(); windowsHello='unverified' }
if ($IncludeSignInHardware) {
  try {
    $present = @(Get-PnpDevice -PresentOnly -ErrorAction Stop)
    $hardware.cameras = @($present | Where-Object { $_.Class -in 'Camera','Image' } |
        Select-Object Class,FriendlyName,Status)
    $hardware.sensors = @($present | Where-Object { $_.Class -in 'Sensor','Sensors' } |
        Select-Object Class,FriendlyName,Status)
    $hardware.inventory = 'read'
  } catch { $hardware.inventory = 'unavailable'; Write-Warning 'Camera and sensor inventory unavailable.' }
}
[ordered]@{
    computer=$env:COMPUTERNAME
    os=(Get-CimInstance Win32_OperatingSystem).Caption
    timeZone=(Get-TimeZone).Id
    privateInterfaces=$private
    accounts=$accounts
    signInHardware=$hardware
    services=@(Get-Service -Name Tailscale,sshd,NextDNSService,AppIDSvc,FamilyPC,FamilyPCWorker -ErrorAction SilentlyContinue |
        Select-Object Name,@{n='state';e={$_.Status.ToString()}},@{n='startup';e={$_.StartType.ToString()}})
    tailnet=[ordered]@{ state=$ts.BackendState; dns=$ts.Self.DNSName; tags=$ts.Self.Tags }
    nextDnsRestartTask=[string]$task.State
} | ConvertTo-Json -Depth 5
