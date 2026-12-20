#Requires -Version 5.1
#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Computer,
      [ValidateSet('Plan','Audit','Enforce','Restore')][string]$Action='Plan',
      [string[]]$BlockedPrograms=@(),[string]$ReviewedSHA256)
. "$PSScriptRoot\Common.ps1"
. "$PSScriptRoot\Policy.ps1"
Assert-FamilyPCMachine $Computer
if ((Get-CimInstance Win32_ComputerSystem).PartOfDomain) { throw 'Use the domain policy owner on a managed computer.' }
$device = Get-Content "$root\device.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$baseline = "$root\applocker-original.xml"
$current = "$root\applocker-current.xml"
$next = "$root\applocker-proposed.xml"
[xml]$local = Get-AppLockerPolicy -Local -Xml
if ($Action -eq 'Plan') {
    if (Test-Path "$root\applocker-applied.xml") {
        $applied = [xml](Get-Content "$root\applocker-applied.xml" -Raw -Encoding UTF8)
        if ($local.OuterXml -cne $applied.OuterXml) { throw 'Local policy changed independently. Review before regenerating.' }
        [xml]$source = Get-Content $baseline -Raw -Encoding UTF8
    } else {
        $source = $local
        if ($local.SelectNodes("//@Name[starts-with(.,'Family PC - ')]").Count) { throw 'Existing Family PC policy needs its original backup.' }
    }
    $local.Save($current)
    $sids = @($device.children | ForEach-Object { $_.sid })
    $plan = New-FamilyPCPolicy -Existing $source -Children $sids -Mode Enabled -BlockedPrograms $BlockedPrograms
    $plan.Save($next)
    Get-AppLockerPolicy -Effective -Xml | Set-Content "$root\applocker-effective.xml" -Encoding UTF8
    [ordered]@{ plan=$next; sha256=(Get-FileHash $next).Hash; enrolled=$sids.Count; status='Plan only' } | ConvertTo-Json
    return
}
if ($Action -eq 'Restore') {
    [xml]$last = Get-Content "$root\applocker-applied.xml" -Encoding UTF8 -Raw
    if ($local.OuterXml -cne $last.OuterXml) { throw 'Policy drift. Preserve later edits and reconcile before restoring.' }
    if ($PSCmdlet.ShouldProcess($Computer,'Restore the previous local AppLocker policy')) {
        Set-AppLockerPolicy -XmlPolicy $baseline
        Move-Item "$root\applocker-applied.xml" "$root\applocker-restored.xml" -Force
    }
    return
}
if (-not $ReviewedSHA256 -or $ReviewedSHA256 -ine (Get-FileHash $next).Hash) { throw 'Review the generated XML and supply its SHA-256.' }
[xml]$before = Get-Content $current -Encoding UTF8 -Raw
if ($before.OuterXml -cne $local.OuterXml) { throw 'Local policy changed. Generate a fresh plan.' }
$admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { $_.SID.Value })
foreach ($child in $device.children) {
    if ($admins -contains $child.sid -or -not (Get-LocalUser -SID $child.sid).Enabled) { throw 'Recheck child account membership.' }
}
[xml]$plan = Get-Content $next -Encoding UTF8 -Raw
$denies = $plan.SelectNodes("//FilePathRule[@Action='Deny']|//FilePublisherRule[@Action='Deny']")
foreach ($deny in $denies) {
    if ($deny.GetAttribute('Name') -like 'Family PC - *' -and $deny.GetAttribute('UserOrGroupSid') -notin $device.children.sid) { throw 'Plan does not match roster.' }
}
if ($Action -eq 'Audit') {
    foreach ($type in @('Exe','Msi','Script','Appx')) {
        $c = $before.SelectSingleNode("/AppLockerPolicy/RuleCollection[@Type='$type']")
        if ($c -and $c.SelectNodes('FilePathRule|FilePublisherRule|FileHashRule').Count -and $c.GetAttribute('EnforcementMode') -ne 'AuditOnly') {
            throw 'Cannot lower existing protection to audit mode.'
        }
        $plan.SelectSingleNode("/AppLockerPolicy/RuleCollection[@Type='$type']").SetAttribute('EnforcementMode','AuditOnly')
    }
    $next = "$root\applocker-audit.xml"
    $plan.Save($next)
}
if ($PSCmdlet.ShouldProcess($Computer,"Apply reviewed child AppLocker policy ($Action)")) {
    if (-not (Test-Path "$root\applocker-applied.xml")) { $before.Save($baseline) }
    Invoke-FamilyNative sc.exe @('config','AppIDSvc','start=','auto')
    Start-Service AppIDSvc
    Set-AppLockerPolicy -XmlPolicy $next
    ([xml](Get-AppLockerPolicy -Local -Xml)).Save("$root\applocker-applied.xml")
    Write-Host 'Review effective policy and test actual child and administrator sessions.'
}
