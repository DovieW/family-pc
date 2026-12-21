#Requires -RunAsAdministrator
#Requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Manual')]
param([Parameter(Mandatory)][string]$Computer,
      [Parameter(ParameterSetName='Manual')][switch]$Rollback,
      [Parameter(ParameterSetName='Schedule')][switch]$Automatic,
      [Parameter(ParameterSetName='Recovery')][switch]$Recover)
. "$PSScriptRoot\Common.ps1"
. "$PSScriptRoot\Release.ps1"
Assert-FamilyPCMachine $Computer
$journal = Join-Path $root 'activation.json'
$gate = [IO.File]::Open("$root\activation.lock",'OpenOrCreate','ReadWrite','None')
try {
    if ($Recover) {
        if (-not (Test-Path -LiteralPath $journal)) { return }
        $prior = (Get-Content -LiteralPath $journal -Encoding UTF8 -Raw | ConvertFrom-Json).previous
        Confirm-FamilyPCRelease $prior
        Invoke-FamilyNative "$prior\FamilyPC.exe" @('validate',$root)
        Restore-FamilyPCRelease $prior
        Publish-FamilyPCActive $prior
        Remove-Item -LiteralPath $journal
        return
    }
    if (Test-Path -LiteralPath $journal) { throw 'Recovery must finish before another update.' }
    $previous = (Get-Content "$root\current.txt" -Encoding UTF8 -Raw).Trim()
    Confirm-FamilyPCRelease $previous
    if ($Rollback) {
        $next = (Get-Content "$root\previous.txt" -Encoding UTF8 -Raw).Trim()
        Confirm-FamilyPCRelease $next
        Invoke-FamilyNative "$next\FamilyPC.exe" @('validate',$root)
    } else {
        $next = Copy-FamilyPCRelease
    }
    $from = [Reflection.AssemblyName]::GetAssemblyName("$previous\FamilyPC.dll").Version
    $to = [Reflection.AssemblyName]::GetAssemblyName("$next\FamilyPC.dll").Version
    $floor = $from
    if (Test-Path -LiteralPath "$root\update-floor.json") {
        $seen = [version](Get-Content "$root\update-floor.json" -Encoding UTF8 -Raw | ConvertFrom-Json).version
        if ($seen -gt [version]$from.ToString(3)) { $floor = $seen }
    }
    # The incoming program verifies a local encrypted snapshot before an
    # upgrade. On rollback, use the current program to read the current schema.
    $reader = if ($Rollback) { $previous } else { $next }
    try {
        Invoke-FamilyNative "$reader\FamilyPC.exe" @('backup',$root,'before-update')
    } catch {
        if (-not $Rollback) {
            Confirm-FamilyPCRelease $next
            Remove-Item -LiteralPath $next -Recurse -Force
        }
        throw
    }
    if ($Automatic) {
        # Check again after staging, under the same lock used for SSH updates.
        if ([version]$to.ToString(3) -le [version]$floor.ToString(3)) { throw 'Release already installed or held.' }
        & "$previous\FamilyPC.exe" quiet $root
        if ($LASTEXITCODE -ne 0) {
            Confirm-FamilyPCRelease $next
            Remove-Item -LiteralPath $next -Force -Recurse
            exit 75
        }
    }
    if ($to -gt $floor) { $floor = $to }
    # Hold failed versions too, so a broken release cannot trigger a restart loop.
    Save-FamilyPCText "$root\update-floor.json" (@{version=$floor.ToString(3)} | ConvertTo-Json -Compress)
    Save-FamilyPCText $journal (@{previous=$previous; next=$next} | ConvertTo-Json -Compress)
    try {
        Switch-FamilyPCRelease -Next $next -Previous $previous -Rollback:$Rollback
    } catch {
        if ($_.Exception.Message -like 'Restored prior release*') {
            Publish-FamilyPCActive $previous
            Remove-Item -LiteralPath $journal
        }
        throw
    }
    $expired = $null
    if (Test-Path "$root\previous.txt") { $expired = (Get-Content "$root\previous.txt" -Raw -Encoding UTF8).Trim() }
    Save-FamilyPCText "$root\previous.txt" $previous
    Publish-FamilyPCActive $next
    Remove-Item -LiteralPath $journal
    # Only retire the former rollback copy. Never delete the supervisor, active
    # program, backup release, household config or database.
    if ($expired -and (Test-Path "$root\supervisor.txt")) {
        $supervisor = (Get-Content "$root\supervisor.txt" -Raw -Encoding UTF8).Trim()
        if ($expired -notin @($supervisor,$previous,$next)) {
            try {
                Confirm-FamilyPCRelease $expired
                if (-not (Get-Process FamilyPC,FamilyCompanion -ErrorAction SilentlyContinue | Where-Object {
                    $_.Path -and (Split-Path -Parent $_.Path) -ieq $expired
                })) { Remove-Item -LiteralPath $expired -Recurse -Force }
            } catch { Write-Warning 'Previous files are still in use. Retaining them.' }
        }
    }
    [ordered]@{status='running'; release=$next; prior=$previous; companion='Reloads at the next safe opportunity'} | ConvertTo-Json
} finally { $gate.Dispose() }
