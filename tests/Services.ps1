#Requires -RunAsAdministrator
# This smoke test uses only fictional profiles on an ephemeral hosted Windows runner.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Hosted runner required.' }
$path = (Resolve-Path 'artifacts').Path
Copy-Item 'ops\*.ps1' $path
. "$path\Common.ps1"
if ((Test-Path $root) -or (Test-Path $program) -or (Get-Service $api,$worker,$care -ErrorAction SilentlyContinue)) { throw 'Dirty machine.' }
$ip = Get-NetIPAddress -AddressFamily IPv4 -AddressState Preferred | Where-Object {
    $_.IPAddress -match '^(10\.|192\.168\.|172\.(1[6-9]|2[0-9]|3[01])\.)'
} | Select-Object -First 1 -ExpandProperty IPAddress
if (-not $ip) { throw 'Runner has no private interface.' }
$fixture = Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Force "$fixture\control")
@"
{"name":"Synthetic preview","address":"$ip","host":"$ip","timeZone":"UTC","enforce":false,
"children":[{"id":"sample","name":"Sample","sid":"S-1-5-21-1-2-3-9001"}]}
"@ | Set-Content -Encoding UTF8 "$fixture\device.json"
@'
{"revision":1,"rules":{"sample":{"school":{"minutes":60,"start":"08:00","end":"17:00"},
"weekend":{"minutes":90,"start":"08:00","end":"17:00"},"sites":["example.org"]}}}
'@ | Set-Content -Encoding UTF8 "$fixture\control\policy.json"
New-NetFirewallRule -Name 'FamilyPC-Test' -DisplayName 'Isolate temporary dashboard' -Direction Inbound -Action Block -Protocol TCP -LocalPort 8443 | Out-Null
try {
    $first = Install-FamilyPCRuntime $fixture $true
    $identity = (Get-CimInstance Win32_Service -Filter "Name='FamilyPC'").StartName
    if ($identity -ne 'NT SERVICE\FamilyPC') { throw "Unexpected dashboard account $identity" }
    Write-Host 'Service identity verified. Checking TLS in an isolated test process.'
    dotnet run --project tests/Checks -c Release --no-build -- service-check $root
    if ($LASTEXITCODE) { throw 'Dashboard integration failed.' }
    Write-Host 'PASS restricted virtual account, LAN TLS, one-use pairing, database access'
    & "$path\Update.ps1" -Computer $env:COMPUTERNAME
    if ((Get-Content "$root\current.txt") -eq $first) { throw 'Update did not switch releases.' }
    & "$path\Update.ps1" -Computer $env:COMPUTERNAME -Rollback
    if ((Get-Content "$root\current.txt") -ne $first) { throw 'Rollback failed.' }
    dotnet run --project tests/Checks -c Release --no-build -- service-check $root
    if ($LASTEXITCODE) { throw 'Dashboard integration failed after rollback.' }
    Write-Host 'PASS Windows upgrade and rollback with paired session intact'
} catch {
    Get-WinEvent -FilterHashtable @{LogName='Application';StartTime=(Get-Date).AddMinutes(-3)} -ErrorAction SilentlyContinue |
      Where-Object { $_.Message -match 'FamilyPC' } | Select-Object -First 4 -ExpandProperty Message
    throw
} finally {
    foreach ($name in @($care,$api,$worker)) {
        if (Get-Service $name -ErrorAction SilentlyContinue) {
            Stop-Service $name -ErrorAction SilentlyContinue
            sc.exe delete $name
        }
    }
    Remove-NetFirewallRule -Name 'FamilyPC-Test'
}
