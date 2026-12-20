#Requires -RunAsAdministrator
# Disposable hosted runner only. No enrolled Windows accounts, LAN listener, DNS edits or browser changes.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'Use a disposable hosted runner.' }
$exe = (Resolve-Path 'artifacts\app\FamilyPC.exe').Path
$root = Join-Path $env:RUNNER_TEMP ([guid]::NewGuid().ToString('N'))
$svc = 'FamilyPCWorker'
if (Get-Service $svc -ErrorAction SilentlyContinue) { throw 'Unexpected existing service.' }
[void](New-Item -ItemType Directory -Force "$root\control","$root\reports")
@'
{"name":"Test","address":"192.168.90.50","host":"192.168.90.50","timeZone":"UTC","enforce":false,
"children":[{"id":"sample","name":"Sample","sid":"S-1-5-21-1-2-3-9001"}]}
'@ | Set-Content -Encoding UTF8 "$root\device.json"
@'
{"revision":1,"rules":{"sample":{"school":{"minutes":60,"start":"08:00","end":"17:00"},
"weekend":{"minutes":90,"start":"08:00","end":"17:00"},"sites":["example.org"]}}}
'@ | Set-Content -Encoding UTF8 "$root\control\policy.json"
& $exe validate $root
if ($LASTEXITCODE) { throw 'Config validation failed.' }
$cmd = '"{0}" worker "{1}"' -f $exe,$root
[void](New-Service -Name $svc -BinaryPathName $cmd -StartupType Manual)
try {
    Start-Service $svc
    $until = (Get-Date).AddSeconds(40)
    do {
        Start-Sleep -Seconds 1
        if ((Get-Service $svc).Status -ne 'Running') { throw 'Worker exited.' }
        $file = Get-Item "$root\reports\family.db" -ErrorAction SilentlyContinue
    } until ($file.Length -gt 0 -or (Get-Date) -gt $until)
    if (-not $file.Length) { throw 'No SQLite report from worker.' }
    Restart-Service $svc
    Start-Sleep -Seconds 3
    if ((Get-Service $svc).Status -ne 'Running') { throw 'Worker did not survive restart.' }
    Write-Host 'PASS actual Windows worker in preview and database restart'
} finally {
    Stop-Service $svc -ErrorAction SilentlyContinue
    sc.exe delete $svc
}
