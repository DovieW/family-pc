$ErrorActionPreference = 'Stop'
$root = Join-Path $env:ProgramData 'FamilyPC'
$program = Join-Path $env:ProgramFiles 'FamilyPC'
$runKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$api = 'FamilyPC'
$worker = 'FamilyPCWorker'
function Assert-FamilyPCMachine([string]$Computer) {
    if ($env:COMPUTERNAME -ine $Computer) { throw "Expected $Computer, found $env:COMPUTERNAME" }
    if (-not [Environment]::Is64BitProcess) { throw 'Use 64-bit Windows PowerShell.' }
}
function Invoke-FamilyNative {
    param([string]$Command, [string[]]$Arguments)
    & $Command @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Command failed ($LASTEXITCODE)" }
}
function Test-FamilyPCServices {
    foreach ($name in @($worker,$api)) {
        (Get-Service $name).WaitForStatus('Running',[timespan]::FromSeconds(35))
    }
    $config = Get-Content (Join-Path $root 'device.json') -Encoding UTF8 -Raw | ConvertFrom-Json
    $stopAt = (Get-Date).AddSeconds(45)
    do {
        Start-Sleep -Milliseconds 1000
        $listener = Get-NetTCPConnection -LocalAddress $config.address -LocalPort 8443 -State Listen -ErrorAction SilentlyContinue
        $pidApi = (Get-CimInstance Win32_Service -Filter "Name='FamilyPC'").ProcessId
        $db = Get-Item "$root\reports\family.db" -ErrorAction SilentlyContinue
        if ($listener -and $listener.OwningProcess -eq $pidApi -and $db -and
            $db.LastWriteTime -ge $script:startedAt.AddSeconds(-1) -and (Get-Service $worker).Status -eq 'Running') { return }
    } until ((Get-Date) -gt $stopAt)
    throw 'Family PC failed the listener and database health check.'
}
function Start-FamilyPCServices {
    $script:startedAt = Get-Date
    Start-Service $worker
    Start-Service $api
    Test-FamilyPCServices
}
function Stop-FamilyPCServices {
    foreach ($name in @($api,$worker)) {
        Stop-Service $name
        (Get-Service $name).WaitForStatus('Stopped',[timespan]::FromSeconds(35))
    }
}
function Set-FamilyPCRelease([string]$Release) {
    if (-not (Test-Path "$Release\FamilyPC.exe") -or -not (Test-Path "$Release\FamilyCompanion.exe")) { throw 'Incomplete release.' }
    foreach ($name in @($api,$worker)) {
        $mode = if ($name -eq $api) { 'serve' } else { 'worker' }
        $svc = Get-CimInstance Win32_Service -Filter "Name='$name'"
        $cmd = '"{0}\FamilyPC.exe" {1} "{2}"' -f $Release,$mode,$root
        $change = Invoke-CimMethod -InputObject $svc -MethodName Change -Arguments @{PathName=$cmd}
        if ($change.ReturnValue -ne 0) { throw "Service change failed for $name" }
    }
    Set-ItemProperty -LiteralPath $runKey -Name FamilyPCCompanion -Value ('"{0}\FamilyCompanion.exe"' -f $Release)
    Set-Content "$root\current.txt" -Encoding UTF8 -Value $Release
}
function Copy-FamilyPCRelease {
    $release = Join-Path $program ([guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory $release)
    Copy-Item "$PSScriptRoot\app\*" $release -Recurse
    $device = Get-Content "$root\device.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    Set-Content "$release\accounts.txt" -Value @($device.children | ForEach-Object { $_.sid }) -Encoding ASCII
    Invoke-FamilyNative "$release\FamilyPC.exe" @('validate',$root)
    return $release
}
