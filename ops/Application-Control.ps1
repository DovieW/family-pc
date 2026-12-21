#Requires -Version 5.1
#Requires -RunAsAdministrator
[CmdletBinding(SupportsShouldProcess)]
param([Parameter(Mandatory)][string]$Computer,
      [ValidateSet('Plan','Audit','Enforce','Restore','CheckRoster','Sync','InspectWorkspace')][string]$Action='Plan',
      [string[]]$BlockedPrograms=@(),[string]$ReviewedSHA256,[switch]$FollowSettings)
. "$PSScriptRoot\Common.ps1"
. "$PSScriptRoot\Policy.ps1"
Assert-FamilyPCMachine $Computer
if ((Get-CimInstance Win32_ComputerSystem).PartOfDomain) { throw 'Use the domain policy owner on a managed computer.' }
$device = Get-Content "$root\device.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$baseline = "$root\applocker-original.xml"
$current = "$root\applocker-current.xml"
$next = "$root\applocker-proposed.xml"
$follow="$root\applocker-follow.json"
$template="$root\applocker-template.xml"
$receipt="$root\applocker-applied.xml"
$roster=@($device.children | ForEach-Object { $_.sid })
if ($Action -notin 'Restore','Plan') {
    $admins = @(Get-LocalGroupMember -SID 'S-1-5-32-544' | ForEach-Object { $_.SID.Value })
    foreach ($sid in $roster) {
        if ($admins -contains $sid -or -not (Get-LocalUser -SID $sid).Enabled) { throw 'Recheck child account membership.' }
    }
}
if ($Action -eq 'CheckRoster') { return }
if ($Action -eq 'InspectWorkspace') {
    # No file output or policy writes. Return effective rules to the worker only.
    if ((Get-Service AppIDSvc).Status -ne 'Running') { throw 'Check Application Identity.' }
    [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false)
    [Console]::Out.Write([string](Get-AppLockerPolicy -Effective -Xml))
    return
}
if ($FollowSettings -and $Action -ne 'Enforce') { throw 'Only the Enforce review can authorize following controls.' }
$guard=[IO.File]::Open("$root\applocker.lock",'OpenOrCreate','ReadWrite','None')
try {
[xml]$local = Get-AppLockerPolicy -Local -Xml
if ($Action -eq 'Sync') {
    $consent=Get-Content $follow -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($consent.sha256 -cne (Get-FileHash $template).Hash -or ($consent.sids -join ',') -cne ($roster -join ',')) { throw 'Review policy after a roster or template change.' }
    [xml]$last=Get-Content $receipt -Encoding UTF8 -Raw
    if ($local.OuterXml -cne $last.OuterXml) { throw 'AppLocker drift. Preserve later edits.' }
    if ((Get-Service AppIDSvc).Status -ne 'Running') { throw 'Check Application Identity.' }
    $requestFile="$root\program-requests.json"
    $stamp=(Get-FileHash $requestFile).Hash + ':' + $device.enforce
    $rows=@()
    if ($device.enforce) {
        $submitted=Get-Content $requestFile -Encoding UTF8 -Raw | ConvertFrom-Json
        if ($null -ne $submitted) { $rows=@($submitted) }
    }
    $catalog=@()
    if (Test-Path "$root\programs.json") { $catalog=@((Get-Content "$root\programs.json" -Encoding UTF8 -Raw | ConvertFrom-Json).executables) }
    $original=[xml](Get-Content $baseline -Raw -Encoding UTF8)
    $reviewed=[xml](Get-Content $template -Raw -Encoding UTF8)
    $desired=Select-FamilyPCPolicy -Template $reviewed -Original $original -Roster $roster -Rows $rows -Catalog $catalog
    if ($stamp -cne $consent.applied) {
        if (-not $PSCmdlet.ShouldProcess($Computer,'Apply the reviewed account policy subset')) { return }
        if ($local.OuterXml -cne $desired.OuterXml) {
            $desired.Save("$root\applocker-sync.xml")
            Set-AppLockerPolicy -XmlPolicy "$root\applocker-sync.xml"
            [xml]$local=Get-AppLockerPolicy -Local -Xml
            $local.Save($receipt)
        }
        if (-not (Test-FamilyPCPolicyMatch $desired $local)) { throw 'Windows did not retain the reviewed child rules.' }
        $consent.applied=$stamp
        Save-FamilyPCText $follow ($consent | ConvertTo-Json -Depth 4)
    }
    # A matching local receipt and an unchanged request are not proof of
    # effective policy. Recheck without rewriting an unchanged selection.
    [xml]$effective=Get-AppLockerPolicy -Effective -Xml
    if (-not (Test-FamilyPCPolicyMatch $desired $effective)) { throw 'Effective AppLocker rules do not match the reviewed selection.' }
    return
}
if ($Action -in 'Audit','Enforce' -and (Test-Path $follow)) { throw 'Restore before changing an active reviewed template.' }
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
        if (Test-Path $follow) { Remove-Item -LiteralPath $follow }
        Move-Item "$root\applocker-applied.xml" "$root\applocker-restored.xml" -Force
    }
    return
}
if (-not $ReviewedSHA256 -or $ReviewedSHA256 -ine (Get-FileHash $next).Hash) { throw 'Review the generated XML and supply its SHA-256.' }
[xml]$before = Get-Content $current -Encoding UTF8 -Raw
if ($before.OuterXml -cne $local.OuterXml) { throw 'Local policy changed. Generate a fresh plan.' }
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
    if ($FollowSettings) {
        Copy-Item -LiteralPath $next -Destination $template -Force
        $before.Save($receipt)
        Save-FamilyPCText $follow ([ordered]@{sha256=(Get-FileHash $template).Hash;sids=$roster;applied=''} | ConvertTo-Json -Depth 4)
        Write-Host 'Worker authorized. Only enrolled accounts with program control enabled in Enforce receive restrictions.'
        return
    }
    Set-AppLockerPolicy -XmlPolicy $next
    ([xml](Get-AppLockerPolicy -Local -Xml)).Save("$root\applocker-applied.xml")
    Write-Host 'Review effective policy and test actual child and administrator sessions.'
}
} finally { $guard.Dispose() }
