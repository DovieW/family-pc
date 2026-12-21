# Shared by the administrator command and isolated registry fixtures.
function Set-FamilyPCChromeHost {
    param([Microsoft.Win32.RegistryKey]$Hive, [string]$Sid, [string]$Release,
          [string]$ExtensionId, [ValidateSet('Manual','Recommended','Required','Remove')][string]$Mode,
          [string]$UpdateUrl,[switch]$EnterpriseManaged)
    if ($Sid -cnotmatch '\AS-1-5-21-(?:[0-9]{1,10}-){3}[0-9]{1,10}\z') { throw 'Invalid child SID.' }
    $folder = Join-Path $program 'chrome'
    $file = Join-Path $folder "$Sid.json"
    $receipt = Join-Path $folder "$Sid.policy"
    $name = 'app.family_pc.requests'
    $hostPath = "Software\Google\Chrome\NativeMessagingHosts\$name"
    $policyPath = 'Software\Policies\Google\Chrome'
    $setting = 'ExtensionSettings'
    $native = $null
    $policy = $null
    try {
        $native = $Hive.OpenSubKey($hostPath, $true)
        $policy = $Hive.OpenSubKey($policyPath, $true)
        $registered = if ($native) { $native.GetValue('', $null, 'DoNotExpandEnvironmentNames') }
        $current = if ($policy) { $policy.GetValue($setting, $null, 'DoNotExpandEnvironmentNames') }
        $saved = if ([IO.File]::Exists($receipt)) { [IO.File]::ReadAllText($receipt) }
        $owned = $saved -and $saved -ceq $current -and $policy.GetValueKind($setting) -eq 'String'

        if ($Mode -eq 'Remove') {
            if ($owned) { $policy.DeleteValue($setting, $false) }
            elseif ($saved -and $null -ne $current) { Write-Warning 'Keeping changed Chrome extension policies.' }
            if ([IO.File]::Exists($file)) {
                if ($registered -ieq $file -and $native.GetValueKind('') -eq 'String') {
                    $native.DeleteValue('', $false)
                } elseif ($null -ne $registered) { Write-Warning 'Keeping a different native messaging registration.' }
                [IO.File]::Delete($file)
            }
            [IO.File]::Delete($receipt)
            return
        }

        if ($ExtensionId -cnotmatch '\A[a-p]{32}\z') { throw 'Check the Chrome extension ID.' }
        if ($UpdateUrl -and (-not $EnterpriseManaged -or $Mode -ne 'Required' -or
            $UpdateUrl -cnotmatch '\Ahttps://[a-z0-9.-]+\.[a-z]{2,}/family-pc/updates\.xml\z' -or
            -not [Uri]::IsWellFormedUriString($UpdateUrl,'Absolute'))) {
            throw 'Self-hosted updates need Required, confirmed enterprise management and a family-pc HTTPS feed.'
        }
        Confirm-FamilyPCRelease $Release
        $exe = Join-Path $Release 'FamilyPC.exe'
        if (-not [IO.File]::Exists($exe)) { throw 'Family PC executable missing.' }
        if ($null -ne $registered -and ($registered -ine $file -or -not [IO.File]::Exists($file) -or
            $native.GetValueKind('') -ne 'String')) { throw 'Existing Chrome host registration. Review it first.' }
        $origin = "chrome-extension://$ExtensionId/"
        if ([IO.File]::Exists($file)) {
            $old = [IO.File]::ReadAllText($file) | ConvertFrom-Json
            if ($old.name -cne $name -or @($old.allowed_origins).Count -ne 1 -or
                $old.allowed_origins[0] -cne $origin) { throw 'Remove the previous Family PC host before changing the extension ID.' }
        }
        if ($Mode -ne 'Manual' -and $null -ne $current -and -not $owned) {
            throw 'Existing ExtensionSettings policy. Use Manual or coordinate with its administrator.'
        }
        $entry = [ordered]@{
            name=$name
            description='Family PC child time and website requests'
            path=$exe
            type='stdio'
            allowed_origins=@($origin)
        }
        [void][IO.Directory]::CreateDirectory($folder)
        Save-FamilyPCText $file ($entry | ConvertTo-Json -Depth 5 -Compress)
        if (-not $native) { $native = $Hive.CreateSubKey($hostPath) }
        $native.SetValue('', $file, 'String')
        if ($Mode -eq 'Manual') {
            if ($owned) { $policy.DeleteValue($setting, $false) }
            [IO.File]::Delete($receipt)
            return
        }
        # Use a reviewed enterprise feed or the official store. Leave toolbar visibility
        # and the Extensions menu to Chrome and the person using this profile.
        $install = if ($Mode -eq 'Required') { 'force_installed' } else { 'normal_installed' }
        $rules = @{}
        $rules[$ExtensionId] = [ordered]@{
            installation_mode=$install
            update_url='https://clients2.google.com/service/update2/crx'
        }
        if ($UpdateUrl) {
            $rules[$ExtensionId]['update_url']=$UpdateUrl
            $rules[$ExtensionId]['override_update_url']=$true
        }
        $json = $rules | ConvertTo-Json -Compress -Depth 5
        if (-not $policy) { $policy = $Hive.CreateSubKey($policyPath) }
        $policy.SetValue($setting, $json, 'String')
        Save-FamilyPCText $receipt $json
    } finally {
        if ($native) { $native.Dispose() }
        if ($policy) { $policy.Dispose() }
    }
}
