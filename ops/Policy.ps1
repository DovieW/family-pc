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
