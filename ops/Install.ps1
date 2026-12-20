#Requires -RunAsAdministrator
#Requires -Version 5.1
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Computer, [Parameter(Mandatory)][string]$Config,
      [switch]$CreateLocalCertificate)
. "$PSScriptRoot\Common.ps1"
Assert-FamilyPCMachine $Computer
$Config = (Resolve-Path -LiteralPath $Config).Path
if ((Test-Path $root) -or (Test-Path $program) -or (Get-Service $api,$worker -ErrorAction SilentlyContinue)) {
    throw 'Existing installation or incomplete setup. Review first or use Update.ps1.'
}
if (Get-ItemProperty $runKey -Name FamilyPCCompanion -ErrorAction SilentlyContinue) { throw 'Startup entry already exists.' }
Invoke-FamilyNative "$PSScriptRoot\app\FamilyPC.exe" @('validate',$Config)
$device = Get-Content "$Config\device.json" -Encoding UTF8 -Raw | ConvertFrom-Json
if ($device.enforce -ne $false) { throw 'First boot must be in preview mode.' }
$ip = Get-NetIPAddress -IPAddress $device.address -AddressFamily IPv4
if (@($ip).Count -ne 1 -or (Get-NetConnectionProfile -InterfaceIndex $ip.InterfaceIndex).NetworkCategory -ne 'Private') {
    throw 'Choose a reserved IPv4 address on the private home network.'
}
if (Get-NetTCPConnection -LocalPort 8443 -State Listen -ErrorAction SilentlyContinue) { throw 'Port 8443 is in use.' }
if (-not $CreateLocalCertificate -and -not (Test-Path "$Config\server.pfx")) { throw 'Provide server.pfx or select -CreateLocalCertificate.' }
$admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { $_.SID.Value })
foreach ($child in $device.children) {
    $user = Get-LocalUser -SID $child.sid
    if (-not $user.Enabled -or $admins -contains $child.sid -or $child.sid -eq [Security.Principal.WindowsIdentity]::GetCurrent().User.Value) {
        throw 'Enroll only enabled standard local users. Keep your recovery administrator separate.'
    }
}
[void](New-Item -ItemType Directory $program)
[void](New-Item -ItemType Directory $root)
Invoke-FamilyNative icacls.exe @($root, '/inheritance:r','/grant:r','*S-1-5-18:(OI)(CI)F','*S-1-5-32-544:(OI)(CI)F')
[void](New-Item -ItemType Directory "$root\control","$root\reports")
Copy-Item "$Config\device.json" $root
Copy-Item "$Config\control\policy.json" "$root\control"
$release = Copy-FamilyPCRelease
if ($CreateLocalCertificate) { Invoke-FamilyNative "$release\FamilyPC.exe" @('certificate',$root) }
else { Copy-Item "$Config\server.pfx" $root }
# The LAN service has a separate virtual account. It can change rules but cannot write activity, executable files or the enrolled account list.
$serveCmd = '"{0}\FamilyPC.exe" serve "{1}"' -f $release,$root
$workCmd = '"{0}\FamilyPC.exe" worker "{1}"' -f $release,$root
[void](New-Service -Name $worker -DisplayName 'Family PC time and browser controls' -BinaryPathName $workCmd -StartupType Automatic)
[void](New-Service -Name $api -DisplayName 'Family PC parent dashboard' -BinaryPathName $serveCmd -StartupType Manual)
Invoke-FamilyNative sc.exe @('config',$api,'obj=',"NT SERVICE\$api",'start=','delayed-auto')
Invoke-FamilyNative sc.exe @('sidtype',$api,'unrestricted')
Invoke-FamilyNative icacls.exe @($root, '/grant', "NT SERVICE\${api}:(OI)(CI)RX")
Invoke-FamilyNative icacls.exe @("$root\control", '/grant', "NT SERVICE\${api}:(OI)(CI)M")
foreach ($name in @($worker,$api)) {
    Invoke-FamilyNative sc.exe @('failure',$name,'reset=','86400','actions=','restart/10000/restart/30000/restart/60000')
    Invoke-FamilyNative sc.exe @('failureflag',$name,'1')
}
Set-FamilyPCRelease $release
Start-FamilyPCServices
New-NetFirewallRule -Name 'FamilyPC-LAN' -DisplayName 'Family PC dashboard on home network' -Direction Inbound -Profile Private -Action Allow -Protocol TCP -LocalPort 8443 -LocalAddress $device.address -InterfaceAlias $ip.InterfaceAlias -RemoteAddress LocalSubnet -Service $api | Out-Null
Write-Host "Preview active at https://$($device.host):8443"
Write-Host "After installing the Home Screen app, issue a code with FamilyPC.exe pair $root"
