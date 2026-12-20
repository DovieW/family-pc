# Family PC settings

The Windows administrator dashboard and the iPhone Home Screen app edit the same protected `control\policy.json` on the PC. A saved change increments its revision. The worker checks for changes every five seconds. A browser or an unloaded Windows profile can take longer to reflect a policy change.

| Scope | Windows administrator | iPhone Home Screen |
| --- | --- | --- |
| One child | Choose the child, then **Child controls** | **Rules → Child controls** |
| Live View, storage and schedule | Choose the child, then **Today** | **Rules** |
| Saved websites and apps | **Websites** and **App limits** | **Rules** |
| Whole computer | **PC options** | **Devices → PC options** |
| Export and import | **PC health → Export settings** or **Review settings file** | Use the Windows administrator or CLI |

## Per-child policy

Each `rules.<id>.options` object accepts the following fields. The defaults match a policy that omits the object. A disabled control keeps saved rules and dependent switch choices for later.

| Key | Default | Effect |
| --- | --- | --- |
| `idleLockMinutes` | `0` | Off at zero. Use 1–240 minutes without input to return an enrolled child to Windows sign-in. Keeps their session and open work. |
| `activity` | `true` | Count active time and foreground app names. Turning this off also suspends daily and foreground app limits. Earlier history remains available permanently. Current sign-in state, explicit requests and Live View have independent purposes. |
| `dailyLimit` | `true` | Apply the daily time budget and same-day bonus. |
| `hours` | `true` | Apply weekday and weekend start and end times independently of the daily allowance. |
| `fiveMinuteWarning` | `true` | Warn the child near the end of a limited day during enforcement. |
| `websites` | `true` | Manage the [browser URL lists](chrome.md) for Chrome and Edge. |
| `blockIncognito` | `true` | Manage Chrome Incognito separately from website filtering. |
| `appLimits` | `true` | Minimize foreground apps at the saved limits while activity is recorded. |
| `requests` | `true` | Allow new requests. Previous replies remain in My time when requests are off. |
| `reminders` | `true` | Permit one reminder per pending, enabled request every 15 minutes. |
| `chromeRequests` | `true` | Allow the optional registered Chrome popup to access requests. Switching off leaves the extension installed and returns an off screen. |
| `askTime` | `true` | Ask for 15 extra minutes when an allowance is active. |
| `askSite` | `true` | Ask for a website when filtering is active. |
| `askApp` | `true` | Ask for an app limit to be lifted when app limits are active. |
| `askInstall` | `true` | Ask for installation help. An adult still reviews and runs the installer separately. |
| `askUsb` | `true` | Ask to use removable storage for 15 minutes. |

Manual pause remains available. The worker checks for the same child and rechecks input just before idle lock. The three-minute idle threshold for measuring time is independent of idle lock. Test lock and resume with an actual standard account and verify that Windows requires sign-in. Preview never disconnects a session.

The sibling fields `school`, `weekend`, `webMode`, `sites`, `blockedSites`, `apps`, `blockStorage` and `shareMode` also travel with the settings. Use `shareMode` values `signin` for a local sharing choice once per sign-in, `ask` for each visit or `off` to disable Live View. Shared sessions always show a visible status and Stop control on the PC. Set `blockStorage` to `false` to remove the Family PC storage restriction. Other Windows policies may still apply.

## Whole-computer policy

The top-level `computer` object has eight switches. Health checks read status. Turning a check on or off leaves the corresponding external program and its Windows configuration alone.

| Key | Default | Effect |
| --- | --- | --- |
| `hardwareStatus` | `false` | Count present camera, imaging and sensor devices by class. No camera activation, photos, face matching or identification. Imaging devices can include scanners. Windows Hello compatibility is unverified. |
| `power` | `true` | Check AC sleep and hibernation. |
| `openSsh` | `true` | Check OpenSSH service and local port 22. |
| `tailscale` | `true` | Check the Tailscale service. |
| `codex` | `true` | Check Codex process ownership and its optional startup task. |
| `adminStartup` | `true` | Check Windows logon settings and the optional administrator task. |
| `applicationControl` | `true` | Inspect AppLocker and Application Identity. Use the separate reviewed Windows policy for installer and launch restrictions. |
| `automaticUpdates` | `true` | Permit the configured signed feed and quiet window. Off stops routine update checks and prevents automatic activation at the final check. Interrupted activation recovery stays available. |

The services still report their own health, worker freshness, storage and browser results, and free disk space. The active recovery administrator is outside the child roster. Keep service credentials, administrator identities, task paths, release verification settings and network configuration local.

## Save rules in a private repository

1. In **Family PC Admin → PC health**, choose **Export settings** and a new file. An export contains schema version 1, `computer` and `profiles` keyed by the enrolled IDs. It includes domain and program names, which can reveal family preferences. Review the IDs and use a private repository.
2. Review the diff and commit only that settings file. The PC has no Git credentials or background Git sync. A parent can continue changing rules offline.
3. On the same enrolled PC, use **Review settings file**. Check the account, current value and proposed value on each row before choosing **Apply changes**. Cancel leaves the rules alone. If another parent saves first, reopen the comparison.

The export omits account display names, Windows SIDs, the device address, pairing data, history, requests, answers, pauses, bonus minutes and temporary permissions. It keeps the IDs assigned at enrollment. Use non-identifying IDs. Applying settings preserves live state. Changing the permanent storage rule clears any temporary USB exception. A settings export cannot restore the database. Keep a separate protected PC backup.

### Use the CLI

From an administrator session in the extracted release, point `$store` at the protected store or a private staging copy. Use a new export path. The check validates the file without changing the policy and prints the current revision and number of differences.

```powershell
$store = Join-Path $env:ProgramData 'FamilyPC'
$file = 'C:\Private\family-pc-settings.json'
.\app\FamilyPC.exe export-settings $store $file
if ($LASTEXITCODE) { throw 'Export failed. Choose a new file.' }
```

After reviewing the version-controlled file, check it against the latest local settings.

```powershell
$review = .\app\FamilyPC.exe check-settings $store $file | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'Invalid settings.' }
$review
```

To apply the reviewed file to that revision, run the following separately.

```powershell
.\app\FamilyPC.exe apply-settings $store $file $review.revision
if ($LASTEXITCODE) { throw 'Settings unchanged. Check the file and review the latest policy.' }
```

Exports never overwrite a file. Imports require a complete settings document with the exact enrolled ID set. Unknown fields, duplicate switches, missing options and invalid ranges fail validation. A stale revision returns exit code 3. Re-export and reconcile concurrent edits before retrying. Start with a fresh export when moving to a new settings schema.

Version 0.4.0 can read older device policies without these options. Save a protected copy of the earlier policy before an upgrade. Earlier binaries can reject the new fields. Validate the intended release and compatible policy together before any downgrade.
