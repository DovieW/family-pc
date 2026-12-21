$ErrorActionPreference = 'Stop'
$root = Join-Path $env:ProgramData 'FamilyPC'
$program = Join-Path $env:ProgramFiles 'FamilyPC'
$runKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$api = 'FamilyPC'
$worker = 'FamilyPCWorker'
$care = 'FamilyPCMaintenance'
function Save-FamilyPCText([string]$Path, [string]$Text) {
    $temp = "$Path.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        [IO.File]::WriteAllText($temp,$Text,[Text.UTF8Encoding]::new($false))
        if ([IO.File]::Exists($Path)) {
            [IO.File]::Replace($temp,$Path,"$temp.bak")
            [IO.File]::Delete("$temp.bak")
        }
        else { [IO.File]::Move($temp,$Path) }
    } finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
}
function Confirm-FamilyPCRelease([string]$Path) {
    if ((Split-Path -Parent $Path) -ine $program -or (Split-Path -Leaf $Path) -cnotmatch '^[0-9a-f]{32}$' -or
        (Get-Item -LiteralPath $Path).Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected release path.'
    }
}
function Update-FamilyPCChromeHosts([string]$Release) {
    # The optional popup must follow both activation and rollback. Manifests
    # live outside the versioned directories, under protected Program Files.
    $folder = Join-Path $program 'chrome'
    if (-not [IO.Directory]::Exists($folder)) { return }
    Confirm-FamilyPCRelease $Release
    $exe = Join-Path $Release 'FamilyPC.exe'
    foreach ($file in Get-ChildItem -LiteralPath $folder -File -Filter '*.json') {
        if ($file.BaseName -cnotmatch '\AS-1-5-21-(?:[0-9]{1,10}-){3}[0-9]{1,10}\z' -or
            $file.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { continue }
        try {
            $entry = [IO.File]::ReadAllText($file.FullName) | ConvertFrom-Json
            if ($entry.name -cne 'app.family_pc.requests' -or $entry.type -cne 'stdio' -or
                @($entry.allowed_origins).Count -ne 1 -or
                $entry.allowed_origins[0] -cnotmatch '\Achrome-extension://[a-p]{32}/\z') {
                throw 'Unexpected Chrome host.'
            }
            if ($entry.path -ine $exe) {
                $entry.path = $exe
                Save-FamilyPCText $file.FullName ($entry | ConvertTo-Json -Depth 5 -Compress)
            }
        } catch {
            # Keep core services recoverable even if an optional host is broken.
            Write-Warning 'A Chrome request host needs repair. Check PC health.'
        }
    }
}
function Publish-FamilyPCActive([string]$Release) {
    Confirm-FamilyPCRelease $Release
    $key = [Microsoft.Win32.Registry]::LocalMachine.CreateSubKey('SOFTWARE\FamilyPC')
    try { $key.SetValue('ActiveRelease',(Split-Path -Leaf $Release)) } finally { $key.Close() }
}
function Assert-FamilyPCMachine([string]$Computer) {
    if ($env:COMPUTERNAME -ine $Computer) { throw "Expected $Computer, found $env:COMPUTERNAME" }
    if (-not [Environment]::Is64BitProcess) { throw 'Use 64-bit Windows PowerShell.' }
}
function Invoke-FamilyNative {
    param([string]$Command, [string[]]$Arguments)
    & $Command @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Command failed ($LASTEXITCODE)" }
}
function Test-FamilyPCProtectionReport($Report,[string]$ReleaseId,[int]$WorkerId,[int]$Revision,[long]$StartedMs,[long]$NowMs) {
    if ($WorkerId -le 0 -or $Revision -lt 1 -or $null -eq $Report) { return $false }
    return ($Report.releaseId -ceq $ReleaseId -and $Report.processId -eq $WorkerId -and
        $Report.revision -eq $Revision -and $Report.sampleMs -ge $StartedMs -and
        $Report.sampleMs -ge ($NowMs-35000) -and $Report.sampleMs -le ($NowMs+5000) -and
        $Report.ready -is [bool] -and $Report.ready -and $Report.pending -is [array] -and $Report.pending.Count -eq 0)
}
function Test-FamilyPCServices([switch]$VerifyProtection) {
    foreach ($name in @($worker,$api)) {
        (Get-Service $name).WaitForStatus('Running',[timespan]::FromSeconds(35))
    }
    $config = Get-Content (Join-Path $root 'device.json') -Encoding UTF8 -Raw | ConvertFrom-Json
    $seconds = if ($VerifyProtection) { 105 } else { 45 }
    $stopAt = (Get-Date).AddSeconds($seconds)
    $waiting='No matching report'
    do {
        Start-Sleep -Milliseconds 1000
        $listener = Get-NetTCPConnection -LocalAddress $config.address -LocalPort 8443 -State Listen -ErrorAction SilentlyContinue
        $pidApi = (Get-CimInstance Win32_Service -Filter "Name='FamilyPC'").ProcessId
        $db = Get-Item "$root\reports\family.db" -ErrorAction SilentlyContinue
        if ($listener -and $listener.OwningProcess -eq $pidApi -and $db -and
            $db.LastWriteTime -ge $script:startedAt.AddSeconds(-1) -and (Get-Service $worker).Status -eq 'Running') {
            if (-not $VerifyProtection) { return }
            $status = Join-Path $root 'reports\candidate-health.json'
            if (Test-Path -LiteralPath $status) {
                $report = Get-Content -LiteralPath $status -Encoding UTF8 -Raw | ConvertFrom-Json
                $releaseId = Split-Path -Leaf ([IO.File]::ReadAllText("$root\current.txt").Trim())
                $workerId = (Get-CimInstance Win32_Service -Filter "Name='FamilyPCWorker'").ProcessId
                $revision = (Get-Content "$root\control\policy.json" -Encoding UTF8 -Raw | ConvertFrom-Json).revision
                $started = ([DateTimeOffset]$script:startedAt).ToUnixTimeMilliseconds()
                $time = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
                if (Test-FamilyPCProtectionReport $report $releaseId $workerId $revision $started $time) { return }
                if ($report.pending.Count) { $waiting = $report.pending -join ', ' }
            }
        }
    } until ((Get-Date) -gt $stopAt)
    if ($VerifyProtection) { throw "Candidate protection checks did not pass. $waiting" }
    throw 'Family PC failed the listener and database health check.'
}
function Start-FamilyPCServices([switch]$VerifyProtection) {
    $script:startedAt = Get-Date
    Start-Service $worker
    Start-Service $api
    Test-FamilyPCServices -VerifyProtection:$VerifyProtection
}
function Stop-FamilyPCServices {
    foreach ($name in @($api,$worker)) {
        Stop-Service $name
        (Get-Service $name).WaitForStatus('Stopped',[timespan]::FromSeconds(35))
    }
}
function Set-FamilyPCRecoveryTasks([string]$Release) {
    $configuration = Get-Content "$root\device.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($profile in $configuration.children) {
        $sid = [string]$profile.sid
        if ($sid -notmatch '^S-1-5-21-(\d+-){3}\d+$') { throw 'Unknown child SID.' }
        # Isolated service checks use nonexistent fictional accounts.
        if (-not (Get-LocalUser -SID $sid -ErrorAction SilentlyContinue)) { continue }
        $taskName = "FamilyPC-Child-$sid"
        $task = Get-ScheduledTask -TaskName $taskName -TaskPath '\' -ErrorAction SilentlyContinue
        if ($task -and $task.Description -ne 'Family PC visible child dashboard recovery') {
            throw 'Conflicting child recovery task. Review it before setup.'
        }
        $action = New-ScheduledTaskAction -Execute "$Release\FamilyCompanion.exe" -Argument '--refresh' -WorkingDirectory $Release
        $principal = New-ScheduledTaskPrincipal -UserId $sid -LogonType Interactive -RunLevel Limited
        $settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
        $definition = New-ScheduledTask -Action $action -Principal $principal -Settings $settings -Description 'Family PC visible child dashboard recovery'
        Register-ScheduledTask -TaskName $taskName -TaskPath '\' -InputObject $definition -Force | Out-Null
    }
}
function Set-FamilyPCRelease([string]$Release) {
    Confirm-FamilyPCRelease $Release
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
    Set-FamilyPCRecoveryTasks $Release
    Update-FamilyPCChromeHosts $Release
    Save-FamilyPCText "$root\current.txt" $Release
}
function Copy-FamilyPCRelease {
    $release = Join-Path $program ([guid]::NewGuid().ToString('N'))
    [void](New-Item -ItemType Directory $release)
    Copy-Item "$PSScriptRoot\app\*" $release -Recurse
    [void](New-Item -ItemType Directory "$release\support")
    foreach ($file in 'Common.ps1','Release.ps1','Update.ps1','Refresh-Maintenance.ps1','Application-Control.ps1','Policy.ps1') {
        Copy-Item -LiteralPath "$PSScriptRoot\$file" -Destination "$release\support"
    }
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
    foreach ($file in 'updates.json','checks.json') {
        if (Test-Path -LiteralPath "$Source\$file") { Copy-Item -LiteralPath "$Source\$file" -Destination $root }
    }
    $release = Copy-FamilyPCRelease
    if ($GenerateCertificate) { Invoke-FamilyNative "$release\FamilyPC.exe" @('certificate',$root) }
    else { Copy-Item "$Source\server.pfx" $root }
    # The LAN service has a separate virtual account. It can change rules but cannot write activity, executable files or the enrolled account list.
    $serveCmd = '"{0}\FamilyPC.exe" serve "{1}"' -f $release,$root
    $workCmd = '"{0}\FamilyPC.exe" worker "{1}"' -f $release,$root
    $careCmd = '"{0}\FamilyPC.exe" care "{1}"' -f $release,$root
    [void](New-Service -Name $worker -DisplayName 'Family PC time and browser controls' -BinaryPathName $workCmd -StartupType Automatic)
    [void](New-Service -Name $api -DisplayName 'Family PC parent dashboard' -BinaryPathName $serveCmd -StartupType Manual)
    [void](New-Service -Name $care -DisplayName 'Family PC release recovery' -BinaryPathName $careCmd -StartupType Manual)
    Invoke-FamilyNative sc.exe @('config',$api,'obj=',"NT SERVICE\$api",'start=','delayed-auto')
    Invoke-FamilyNative sc.exe @('sidtype',$api,'unrestricted')
    Invoke-FamilyNative icacls.exe @($root, '/grant', "NT SERVICE\${api}:(OI)(CI)RX")
    Invoke-FamilyNative icacls.exe @("$root\control", '/grant', "NT SERVICE\${api}:(OI)(CI)M")
    foreach ($name in @($worker,$api,$care)) {
        Invoke-FamilyNative sc.exe @('failure',$name,'reset=','86400','actions=','restart/10000/restart/30000/restart/60000')
        Invoke-FamilyNative sc.exe @('failureflag',$name,'1')
    }
    Set-FamilyPCRelease $release
    Start-FamilyPCServices
    Publish-FamilyPCActive $release
    Save-FamilyPCText "$root\supervisor.txt" $release
    Invoke-FamilyNative sc.exe @('config',$care,'start=','delayed-auto')
    Start-Service $care
    (Get-Service $care).WaitForStatus('Running',[timespan]::FromSeconds(35))
    return $release
}

# Reads the per-list receipts written by the worker. The original format had
# only an ownership marker on the browser and numbered entries in each list.
function Remove-FamilyPCBrowserLists([Microsoft.Win32.RegistryKey]$Browser) {
    if ($Browser.GetValue('FamilyPCManaged') -ne 1) { return }
    foreach ($list in 'URLBlocklist','URLAllowlist') {
        $receipt = "FamilyPCManaged$list"
        $previous = $Browser.GetValue($receipt)
        $key = $Browser.OpenSubKey($list,$true)
        if ($key) {
            try {
                foreach ($name in $key.GetValueNames()) {
                    $index = 0
                    if ([int]::TryParse($name,[ref]$index) -and $index -gt 0 -and "$index" -ceq $name -and
                        ($null -eq $previous -or ($previous -is [string[]] -and $index -le $previous.Length -and
                        [string]::Equals($key.GetValue($name),$previous[$index-1],[StringComparison]::Ordinal)))) {
                        $key.DeleteValue($name,$false)
                    }
                }
                $empty = $key.ValueCount -eq 0 -and $key.SubKeyCount -eq 0
            } finally { $key.Dispose() }
            if ($empty) { $Browser.DeleteSubKey($list,$false) }
            else { Write-Warning "Unrecognized entries in $list were preserved. Review the effective browser policies." }
        }
        $Browser.DeleteValue($receipt,$false)
    }
    $Browser.DeleteValue('FamilyPCManaged',$false)
}
