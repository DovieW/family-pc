# Use only generated XML with Test-AppLockerPolicy. No live policy, user,
# service, package or application is created or changed by this rehearsal.
$ErrorActionPreference='Stop'
. "$PSScriptRoot/../ops/Policy.ps1"
[xml]$empty='<AppLockerPolicy Version="1"></AppLockerPolicy>'
$current=[Security.Principal.WindowsIdentity]::GetCurrent()
try {
    $identity=$current.Name
    $sid=$current.User.Value
} finally {
    $current.Dispose()
}
if ($sid -notmatch '^S-1-5-21-(\d+-){3}\d+$') { throw 'Use an isolated local Windows account.' }
$other='S-1-5-21-1-2-3-1001'
if ($other -eq $sid) { throw 'Choose a different synthetic SID.' }
$folder=Join-Path ([IO.Path]::GetTempPath()) ('family-policy-'+[guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($folder)
try {
    $xml=Join-Path $folder 'review.xml'
    $program=Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    $system=Join-Path $env:windir 'System32\whoami.exe'
    $installer=Join-Path $env:windir 'System32\msiexec.exe'
    $portable=Join-Path $folder 'sample.exe'
    $script=Join-Path $folder 'sample.ps1'
    Copy-Item -LiteralPath $system -Destination $portable
    Set-Content -LiteralPath $script -Value '# This file is never run.' -Encoding ascii
    foreach ($file in @($program,$system,$installer,$portable,$script)) {
        if (!(Test-Path -LiteralPath $file -PathType Leaf)) { throw 'Missing test file.' }
    }
    function Test-Decision([string]$File,[string]$Expected,[string]$Label) {
        $decision=@(Test-AppLockerPolicy -XmlPolicy $xml -Path $File -User $identity)
        if ($decision.Count -ne 1 -or $decision[0].PolicyDecision -ne $Expected) {
            throw "Offline simulation failed for $Label. Expected $Expected and got $($decision.PolicyDecision)."
        }
    }
    # Submit the same current user to three offline policies. Only the XML
    # changes. Run no samples and never apply the results.
    $template=New-FamilyPCPolicy $empty @($sid,$other)
    $template.Save($xml)
    Test-Decision $system Allowed 'child Windows program'
    Test-Decision $program Allowed 'child administrator-managed program'
    Test-Decision $portable Denied 'child portable executable'
    Test-Decision $script Denied 'child script'
    Test-Decision $installer Denied 'child Windows Installer'
    $row=[pscustomobject]@{sid=$sid;blocked=@($program)}
    $selected=Select-FamilyPCPolicy $template $empty @($sid,$other) @($row) @($program)
    $selected.Save($xml)
    Test-Decision $program Denied 'child reviewed application limit'
    Test-Decision $system Allowed 'unrelated child program'
    $row=[pscustomobject]@{sid=$other;blocked=@($program)}
    $adult=Select-FamilyPCPolicy $template $empty @($sid,$other) @($row) @($program)
    $adult.Save($xml)
    foreach ($file in @($system,$program,$portable,$script,$installer)) { Test-Decision $file Allowed 'unrestricted account' }
    Write-Host 'PASS offline Windows AppLocker decisions, scoped program limits and unrestricted administrator'
} finally {
    Remove-Item -LiteralPath $folder -Force -Recurse
}
