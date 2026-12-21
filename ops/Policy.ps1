# Pure XML generation. No machine configuration is read or written here.
function New-FamilyPCPolicy {
    param([Parameter(Mandatory)][xml]$Existing, [Parameter(Mandatory)][string[]]$Children,
          [ValidateSet('AuditOnly','Enabled')][string]$Mode='Enabled',
          [string[]]$BlockedPrograms=@())
    [xml]$doc = $Existing.OuterXml
    $policy = $doc.DocumentElement
    if ($policy.Name -ne 'AppLockerPolicy') { throw 'Expected AppLocker XML.' }
    foreach ($sid in $Children) {
        if ($sid -notmatch '^S-1-5-21-(\d+-){3}\d+$') { throw 'Invalid local user SID.' }
    }
    foreach ($file in $BlockedPrograms) {
        if ($file -notmatch '^[A-Za-z]:\\Program Files( \(x86\))?\\[^*?%]+\.exe$' -or $file -match '\.\.|[\r\n]') {
            throw 'Additional denials must name an executable in Program Files.'
        }
    }
    function Add-Rule([System.Xml.XmlElement]$Collection,[string]$Sid,[string]$Action,
        [string]$Name,[string]$Value,[string[]]$Exceptions=@()) {
        $packaged = $Collection.GetAttribute('Type') -eq 'Appx'
        $element = if ($packaged) { 'FilePublisherRule' } else { 'FilePathRule' }
        $rule = $doc.CreateElement($element)
        $rule.SetAttribute('Id',[guid]::NewGuid().ToString())
        $rule.SetAttribute('Name',"Family PC - $Name")
        $rule.SetAttribute('Description','Family PC child account controls')
        $rule.SetAttribute('UserOrGroupSid',$Sid)
        $rule.SetAttribute('Action',$Action)
        $conditions = $doc.CreateElement('Conditions')
        if ($packaged) {
            $condition = $doc.CreateElement('FilePublisherCondition')
            $condition.SetAttribute('PublisherName','*')
            $condition.SetAttribute('ProductName',$Value)
            $condition.SetAttribute('BinaryName','*')
            $versions = $doc.CreateElement('BinaryVersionRange')
            $versions.SetAttribute('LowSection','0.0.0.0')
            $versions.SetAttribute('HighSection','*')
            [void]$condition.AppendChild($versions)
        } else {
            $condition = $doc.CreateElement('FilePathCondition')
            $condition.SetAttribute('Path',$Value)
        }
        [void]$conditions.AppendChild($condition)
        [void]$rule.AppendChild($conditions)
        if ($Exceptions.Count) {
            $except = $doc.CreateElement('Exceptions')
            foreach ($path in $Exceptions) {
                $node = $doc.CreateElement('FilePathCondition')
                $node.SetAttribute('Path',$path)
                [void]$except.AppendChild($node)
            }
            [void]$rule.AppendChild($except)
        }
        [void]$Collection.AppendChild($rule)
    }
    foreach ($type in @('Exe','Msi','Script','Appx')) {
        $collection = $policy.SelectSingleNode("RuleCollection[@Type='$type']")
        if ($null -eq $collection) {
            $collection = $doc.CreateElement('RuleCollection')
            $collection.SetAttribute('Type',$type)
            [void]$policy.AppendChild($collection)
        }
        $existingRules = @($collection.SelectNodes('FilePathRule|FilePublisherRule|FileHashRule'))
        if ($existingRules.Count -eq 0) {
            # Populating an empty collection otherwise changes the default for every user.
            Add-Rule $collection 'S-1-1-0' 'Allow' 'Preserve previous unrestricted default' '*'
        } elseif ($Mode -eq 'AuditOnly' -and $collection.GetAttribute('EnforcementMode') -ne 'AuditOnly') {
            throw "Existing $type rules may already be enforced. Do not downgrade them to audit. Review the plan offline."
        } elseif ($Mode -eq 'Enabled' -and $collection.GetAttribute('EnforcementMode') -eq 'AuditOnly') {
            throw "Enabling unrelated audit rules would affect other users. Reconcile the $type collection first."
        }
        $collection.SetAttribute('EnforcementMode',$Mode)
        foreach ($sid in $Children) {
            switch ($type) {
                'Msi' { Add-Rule $collection $sid 'Deny' 'Windows Installer packages' '*' }
                'Script' { Add-Rule $collection $sid 'Deny' 'Script files' '*' }
                'Exe' {
                    Add-Rule $collection $sid 'Deny' 'Only Windows and administrator-installed programs' '*' @('%WINDIR%\*','%PROGRAMFILES%\*')
                    foreach ($file in @('%WINDIR%\Temp\*','%WINDIR%\Tasks\*','%WINDIR%\System32\msiexec.exe','%WINDIR%\SysWOW64\msiexec.exe') + $BlockedPrograms) {
                        Add-Rule $collection $sid 'Deny' 'Restricted executable or directory' $file
                    }
                }
                'Appx' {
                    foreach ($package in @('Microsoft.WindowsStore','Microsoft.DesktopAppInstaller')) {
                        Add-Rule $collection $sid 'Deny' $package $package
                    }
                }
            }
        }
    }
    return $doc
}

# Derive a subset of an already reviewed template. The only additions allowed
# are exact executable denials for the SID in that row, from a local catalog.
function Select-FamilyPCPolicy {
    param([Parameter(Mandatory)][xml]$Template,[Parameter(Mandatory)][xml]$Original,
          [Parameter(Mandatory)][string[]]$Roster,[object[]]$Rows=@(),[string[]]$Catalog=@())
    if (-not $Rows.Count) { return [xml]$Original.OuterXml }
    [xml]$doc=$Template.OuterXml
    $bySid=@{}
    foreach ($entry in $Rows) {
        $sid=$entry.sid
        if ($sid -cnotmatch '^S-1-5-21-(\d+-){3}\d+$' -or $sid -cnotin $Roster -or $bySid.ContainsKey($sid)) { throw 'Unreviewed or duplicate account.' }
        $bySid[$sid]=$entry
    }
    foreach ($rule in @($doc.SelectNodes("//*[@Action='Deny' and starts-with(@Name,'Family PC - ')]"))) {
        $sid=$rule.GetAttribute('UserOrGroupSid')
        if ($sid -cnotin $Roster) { throw 'The reviewed template contains another account.' }
        if (-not $bySid.ContainsKey($sid)) { [void]$rule.ParentNode.RemoveChild($rule) }
    }
    $collection=$doc.SelectSingleNode("/AppLockerPolicy/RuleCollection[@Type='Exe']")
    foreach ($entry in $Rows) {
        $sid=$entry.sid
        $example=$collection.SelectSingleNode("FilePathRule[@Action='Deny' and @Name='Family PC - Restricted executable or directory' and @UserOrGroupSid='$sid']")
        if (-not $example) { throw 'The template lacks this child.' }
        foreach ($exe in $entry.blocked) {
            if ($exe -cnotin $Catalog -or $exe -notmatch '\A[A-Za-z]:\\Program Files( \(x86\))?\\[^*?%:"<>|]+\.exe\z' -or $exe -match '\\\.\.?\\|[\r\n]') {
                throw 'A program needs local review.'
            }
            $copy=$example.CloneNode($true)
            $copy.SetAttribute('Name','Family PC - Current application limit')
            $copy.SetAttribute('Id',[guid]::NewGuid().ToString())
            $copy.SelectSingleNode("Conditions/FilePathCondition").SetAttribute('Path',$exe)
            [void]$collection.AppendChild($copy)
        }
    }
    return $doc
}


# Compare the Family PC rules only. Windows may reorder collections, rules
# and exceptions, normalize case, and assign new GUIDs to reviewed limits.
# Keep the action, SID, enforcement mode, predicates and exceptions intact.
function Test-FamilyPCPolicyMatch {
    param([Parameter(Mandatory)][xml]$Expected,[Parameter(Mandatory)][xml]$Observed)
    function Get-FamilyPCPredicate([System.Xml.XmlElement]$Element) {
        $fields = @($Element.Attributes | ForEach-Object { $_.LocalName + '=' + $_.Value } | Sort-Object)
        $children = @($Element.SelectNodes('*') | ForEach-Object { Get-FamilyPCPredicate $_ } | Sort-Object)
        # Separator characters below are not valid in XML attributes.
        return $Element.LocalName + [char]31 + ($fields -join [char]31) + [char]30 + ($children -join [char]29)
    }
    function Get-FamilyPCConditions([xml]$Policy) {
        foreach ($rule in $Policy.SelectNodes("/AppLockerPolicy/RuleCollection/*[starts-with(@Name,'Family PC - ')]")) {
            $collection=$rule.ParentNode
            $parts=@($collection.GetAttribute('Type'),$collection.GetAttribute('EnforcementMode'),$rule.LocalName,
                $rule.GetAttribute('Action'),$rule.GetAttribute('UserOrGroupSid'))
            $parts+=@($rule.SelectNodes('*') | Where-Object { $_.LocalName -ne 'Exceptions' -or $_.SelectNodes('*').Count } |
                ForEach-Object { Get-FamilyPCPredicate $_ } | Sort-Object)
            ($parts -join [char]28).ToUpperInvariant()
        }
    }
    if ($Expected.DocumentElement.LocalName -ne 'AppLockerPolicy' -or $Observed.DocumentElement.LocalName -ne 'AppLockerPolicy') {
        return $false
    }
    $planned=@(Get-FamilyPCConditions $Expected | Sort-Object)
    $actual=@(Get-FamilyPCConditions $Observed | Sort-Object)
    return $planned.Count -eq $actual.Count -and ($planned -join [char]27) -ceq ($actual -join [char]27)
}
