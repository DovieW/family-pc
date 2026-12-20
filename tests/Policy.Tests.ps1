$ErrorActionPreference='Stop'
. "$PSScriptRoot/../ops/Policy.ps1"
[xml]$blank='<AppLockerPolicy Version="1"></AppLockerPolicy>'
$sids=@('S-1-5-21-1-2-3-1001','S-1-5-21-1-2-3-1002')
$doc=New-FamilyPCPolicy $blank $sids -BlockedPrograms @('C:\Program Files\Example\Editor.exe')
if ($doc.SelectNodes("//RuleCollection[@EnforcementMode='Enabled']").Count -ne 4) { throw 'Missing collections' }
if ($doc.SelectNodes("//*[@Action='Allow' and @UserOrGroupSid='S-1-1-0']").Count -ne 4) { throw 'Missing existing default' }
foreach ($deny in $doc.SelectNodes("//*[@Action='Deny']")) {
    if ($deny.GetAttribute('UserOrGroupSid') -notin $sids) { throw 'Denial applies outside roster' }
}
foreach ($sid in $sids) {
    if ($doc.SelectNodes("//FilePublisherRule[@Action='Deny' and @UserOrGroupSid='$sid']").Count -ne 2) { throw 'Need package denials' }
    if ($doc.SelectNodes("//RuleCollection[@Type='Msi']/FilePathRule[@UserOrGroupSid='$sid']/Conditions/FilePathCondition[@Path='*']").Count -ne 1) { throw 'Need MSI rule' }
}
[xml]$prior='<AppLockerPolicy Version="1"><RuleCollection Type="Exe" EnforcementMode="Enabled"><FilePathRule Name="Existing" Action="Deny"/></RuleCollection></AppLockerPolicy>'
$added=New-FamilyPCPolicy $prior $sids
if ($added.SelectNodes("//*[@Name='Existing']").Count -ne 1 -or $added.SelectNodes("//RuleCollection[@Type='Exe']/*[@Action='Allow']").Count) { throw 'Changed existing rules' }
try { New-FamilyPCPolicy $prior $sids -Mode AuditOnly; throw 'Downgraded protection' } catch { if ($_.Exception.Message -notlike 'Existing Exe*') { throw } }
Write-Host 'PASS scoped installer, package, script and executable policy generation and preservation'
