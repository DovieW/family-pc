#Requires -RunAsAdministrator
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Computer)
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
[ordered]@{
    computer=$env:COMPUTERNAME
    os=(Get-CimInstance Win32_OperatingSystem).Caption
    timeZone=(Get-TimeZone).Id
    privateInterfaces=$private
    accounts=$accounts
    services=@(Get-Service -Name Tailscale,sshd,NextDNSService,AppIDSvc,FamilyPC,FamilyPCWorker -ErrorAction SilentlyContinue |
        Select-Object Name,@{n='state';e={$_.Status.ToString()}},@{n='startup';e={$_.StartType.ToString()}})
    tailnet=[ordered]@{ state=$ts.BackendState; dns=$ts.Self.DNSName; tags=$ts.Self.Tags }
    nextDnsRestartTask=[string]$task.State
} | ConvertTo-Json -Depth 5
