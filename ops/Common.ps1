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
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut((Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'Family PC Admin.lnk'))
    $shortcut.TargetPath = "$Release\FamilyCompanion.exe"
    $shortcut.Arguments = '--admin'
    $shortcut.WorkingDirectory = $Release
    $shortcut.Save()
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
function Install-FamilyPCRuntime([string]$Source, [bool]$GenerateCertificate) {
    [void](New-Item -ItemType Directory $program)
    [void](New-Item -ItemType Directory $root)
    Invoke-FamilyNative icacls.exe @($root, '/inheritance:r','/grant:r','*S-1-5-18:(OI)(CI)F','*S-1-5-32-544:(OI)(CI)F')
    [void](New-Item -ItemType Directory "$root\control","$root\reports")
    Copy-Item "$Source\device.json" $root
    Copy-Item "$Source\control\policy.json" "$root\control"
    $release = Copy-FamilyPCRelease
    if ($GenerateCertificate) { Invoke-FamilyNative "$release\FamilyPC.exe" @('certificate',$root) }
    else { Copy-Item "$Source\server.pfx" $root }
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
    return $release
}
