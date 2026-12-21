# Only the test subtree and a disposable directory are modified.
$ErrorActionPreference = 'Stop'
foreach ($file in 'Backup.ps1','Application-Control.ps1','Policy.ps1','Chrome.ps1','Common.ps1','Set-ChromeExtension.ps1','Restore-Browsers.ps1','Inspect-PC.ps1') {
    $parseErrors = $null
    [void][Management.Automation.Language.Parser]::ParseFile(
        (Resolve-Path "$PSScriptRoot/../ops/$file").Path, [ref]$null, [ref]$parseErrors)
    if ($parseErrors) { throw ($parseErrors -join ' ') }
}
if ([Environment]::OSVersion.Platform -ne 'Win32NT') { return }
. "$PSScriptRoot/../ops/Common.ps1"
. "$PSScriptRoot/../ops/Chrome.ps1"
$fixtureName = 'FamilyPCFixture-' + [Guid]::NewGuid().ToString('N')
$program = Join-Path ([IO.Path]::GetTempPath()) $fixtureName
$fixture = "Software\$fixtureName"
$hive = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($fixture)
$rules = $hive.CreateSubKey('Software\Policies\Google\Chrome')
$bridge = $hive.CreateSubKey('Software\Google\Chrome\NativeMessagingHosts\app.family_pc.requests')
try {
    $first = Join-Path $program ([Guid]::NewGuid().ToString('N'))
    $second = Join-Path $program ([Guid]::NewGuid().ToString('N'))
    foreach ($folder in $first,$second) {
        [void][IO.Directory]::CreateDirectory($folder)
        [IO.File]::WriteAllText("$folder\FamilyPC.exe",'fixture')
    }
    $sid = 'S-1-5-21-100-200-300-1001'
    $file = "$program\chrome\$sid.json"
    $id = 'abcdefghijklmnopabcdefghijklmnop'
    function Invoke-Sample([string]$Mode,[string]$IdToUse=$id) {
        Set-FamilyPCChromeHost -Hive $hive -Sid $sid -Release $first -ExtensionId $IdToUse -Mode $Mode
    }
    function Assert-Refusal([scriptblock]$Operation, [string]$Message) {
        try { & $Operation } catch { if ($_.Exception.Message -like $Message) { return }; throw }
        throw "Expected refusal $Message"
    }
    function Assert-Bridge([string]$Path) {
        $entry = [IO.File]::ReadAllText($file) | ConvertFrom-Json
        if ($bridge.GetValue('') -ne $file -or $entry.name -cne 'app.family_pc.requests' -or
            $entry.type -cne 'stdio' -or $entry.path -ne "$Path\FamilyPC.exe" -or
            $entry.allowed_origins -isnot [array] -or $entry.allowed_origins.Count -ne 1 -or
            $entry.allowed_origins[0] -cne "chrome-extension://$id/") { throw 'Incorrect native host manifest.' }
    }
    function Assert-Setting([string]$Expected) {
        $doc = $rules.GetValue('ExtensionSettings') | ConvertFrom-Json
        $item = $doc.$id
        if ($item.installation_mode -ne $Expected -or $item.update_url -ne 'https://clients2.google.com/service/update2/crx' -or
            @($item.PSObject.Properties).Count -ne 2 -or @($doc.PSObject.Properties).Count -ne 1) {
            throw 'Incorrect extension policy or additional settings.'
        }
    }
    $foreign = '{"*":{"installation_mode":"blocked"}}'
    $rules.SetValue('ExtensionSettings',$foreign)
    $rules.SetValue('IncognitoModeAvailability',1)
    foreach ($invalid in @('','*',$id.ToUpperInvariant(),"$id X",($id + [char]10))) {
        Assert-Refusal { Invoke-Sample Manual $invalid } 'Check the Chrome extension ID*'
    }
    $bridge.SetValue('','other.json')
    Assert-Refusal { Invoke-Sample Manual } 'Existing Chrome host*'
    $bridge.DeleteValue('')
    Assert-Refusal { Invoke-Sample Required } 'Existing ExtensionSettings*'
    if ([IO.File]::Exists($file)) { throw 'Refused setup made changes.' }
    Invoke-Sample Manual
    Assert-Bridge $first
    if ($rules.GetValue('ExtensionSettings') -cne $foreign) { throw 'Manual setup changed policies.' }
    Assert-Refusal { Invoke-Sample Manual ('p'*32) } 'Remove the previous*'
    $rules.DeleteValue('ExtensionSettings')
    Invoke-Sample Recommended
    Assert-Setting normal_installed
    Invoke-Sample Required
    Invoke-Sample Required
    Assert-Setting force_installed
    $feed='https://downloads.example.org/family-pc/updates.xml'
    Assert-Refusal { Set-FamilyPCChromeHost $hive $sid $first $id Required $feed } 'Self-hosted*'
    Assert-Refusal { Set-FamilyPCChromeHost $hive $sid $first $id Required 'http://example.org/family-pc/updates.xml' -EnterpriseManaged } 'Self-hosted*'
    Set-FamilyPCChromeHost $hive $sid $first $id Required $feed -EnterpriseManaged
    $actual=($rules.GetValue('ExtensionSettings') | ConvertFrom-Json).$id
    if ($actual.update_url -cne $feed -or $actual.override_update_url -ne $true -or $actual.installation_mode -cne 'force_installed' -or $actual.toolbar_pin) { throw 'Incorrect private feed policy' }
    Update-FamilyPCChromeHosts $second
    Assert-Bridge $second
    Update-FamilyPCChromeHosts $first
    Assert-Bridge $first
    Invoke-Sample Manual
    if ($null -ne $rules.GetValue('ExtensionSettings')) { throw 'Managed setting survived manual selection.' }
    Invoke-Sample Recommended
    Invoke-Sample Remove
    Invoke-Sample Remove
    if ($bridge.GetValue('') -or $rules.GetValue('ExtensionSettings') -or [IO.File]::Exists($file) -or
        [IO.File]::Exists("$program\chrome\$sid.policy")) { throw 'Incomplete cleanup.' }
    Invoke-Sample Recommended
    $bridge.SetValue('','changed.json')
    $rules.SetValue('ExtensionSettings',$foreign)
    Invoke-Sample Remove
    if ($bridge.GetValue('') -ne 'changed.json' -or $rules.GetValue('ExtensionSettings') -cne $foreign -or
        $rules.GetValue('IncognitoModeAvailability') -ne 1) { throw 'Unrelated settings were changed.' }
    $rules.SetValue('FamilyPCManaged',1)
    $rules.SetValue('FamilyPCManagedURLAllowlist',[string[]]@('https://one.example','https://two.example'),[Microsoft.Win32.RegistryValueKind]::MultiString)
    $rules.SetValue('FamilyPCManagedURLBlocklist',[string[]]@('*'),[Microsoft.Win32.RegistryValueKind]::MultiString)
    $examples = $rules.CreateSubKey('URLAllowlist')
    try {
        $examples.SetValue('1','https://one.example')
        $examples.SetValue('2','https://edited.example')
        $examples.SetValue('3','https://extra.example')
        Remove-FamilyPCBrowserLists $rules
        if ($examples.GetValue('1') -or $examples.GetValue('2') -cne 'https://edited.example' -or
            $examples.GetValue('3') -cne 'https://extra.example' -or $rules.GetValue('FamilyPCManaged') -or
            $rules.GetValue('FamilyPCManagedURLAllowlist') -or $rules.GetValue('FamilyPCManagedURLBlocklist') -or
            $rules.GetValue('ExtensionSettings') -cne $foreign) { throw 'Incorrect URL policy removal.' }
    } finally { $examples.Dispose() }
    Write-Host 'PASS isolated Chrome registration, store policies, activation, rollback, conflicts and cleanup'
} finally {
    $rules.Dispose()
    $bridge.Dispose()
    $hive.Dispose()
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($fixture,$false)
    if ([IO.Directory]::Exists($program)) { [IO.Directory]::Delete($program,$true) }
}
