# Family PC settings

The Windows administrator dashboard and the iPhone Home Screen app edit the same protected `control\policy.json` on the PC. A saved change increments its revision. The worker checks for changes every five seconds. A browser or an unloaded Windows profile can take longer to reflect a policy change.

| Scope | Windows administrator | iPhone Home Screen |
| --- | --- | --- |
| One child | Choose the child, then **Child controls** | **Rules → Child controls** |
| Live View, storage and schedule | Choose the child, then **Today** | **Rules** |
| Saved websites and apps | **Websites** and **App limits** | **Rules** |
| [Family tools](family.md) | **Today → Family tools** | **Rules → Family tools** |
| Parent identities and pairing | **PC health → Parents & phones** | **Devices** can sign out this phone |
| Whole computer | **PC options** | **Devices → PC options** |
| Installed software and network approval | **Programs → Local Windows setup** for paths, Windows policy review and rollback | **Rules → Programs on this PC** for inventory, limits and permissions |
| Temporary access | **Today → Give access** or **Temporary access** | **Rules → Give access** or a current exception |
| All children | **Requests** | **Inbox** |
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
| `weekdays` | `true` | Use per-weekday overrides. Turn off to use the weekday and weekend defaults. |
| `exceptions` | `true` | Apply date overrides before checking the weekly pattern. |
| `autoRequest` | `true` | Request extra time once at an active daily cutoff during enforcement if time requests are available. |
| `askInternet` | `true` | Ask to let an app go online when app-specific internet rules are on. |
| `webHistory` | `false` | With activity on, record the foreground Chrome domain and active seconds from the reporting extension. |
| `fullHistory` | `false` | Include ordinary URLs and titles in new visits. Both the extension and the PC filter sensitive details. Requires website history. |
| `siteLimits` | `true` | Apply domain budgets when activity, website history and filtering are enabled. |
| `programControl` | `false` | Apply locally authorized child launch and installer restrictions in Enforce mode. |
| `internetControl` | `false` | Apply the approved executable list to new connections after local authorization. An empty list allows no apps. |
| `requireChrome` | `false` | During enforcement, suspend Chrome internet after two minutes of missing reports while Chrome is open. Requires filtering and internet control. |
| `recoverCompanion` | `true` | Retry the visible child dashboard at 10, 30, 65 and 100 seconds during an outage in Enforce. |
| `requireCompanion` | `true` | Return to sign-in after two minutes without the dashboard if activity and app limits are on. |
| `savedIdleMinutes` | `10` | Retain the last enabled idle-lock duration, 1–240 minutes. |
| `inactiveMinutes` | `3` | Stop counting after 1–60 minutes without input unless the selected counting mode allows more. |
| `warningMinutes` | `5` | Warn with 1–60 minutes left when the time warning is on. The original key is still `fiveMinuteWarning`. |
| `accounting` | `playback` | Count recent input or observed foreground playback. `input` uses recent input alone. `unlocked` counts the entire unlocked session. |
| `blockGuest` | `false` | Request Chrome Guest blocking for the enrolled Windows user. Verify effective management in Chrome. |

Manual pause remains available. The worker checks for the same child and rechecks input just before idle lock. The configurable inactivity threshold for measuring time is independent of idle lock. Test lock and resume with an actual standard account and verify that Windows requires sign-in. Preview never disconnects a session.

The sibling fields `school`, `weekend`, `webMode`, `sites`, `blockedSites`, `apps`, `blockStorage` and `shareMode` also travel with the settings. Use `shareMode` values `signin` for a local sharing choice once per sign-in, `ask` for each visit or `off` to disable Live View. Shared sessions always show a visible status and Stop control on the PC. Set `blockStorage` to `false` to remove the Family PC storage restriction. Other Windows policies may still apply.

## Calendars, limits and exceptions

The PC's configured time zone determines weekday, midnight and date changes. Each profile keeps `school` and `weekend` defaults. A date takes priority over the weekday, including when a date is closed. Use a full weekday name or an ISO date. Up to 12 non-overlapping windows are supported per day. Enter `24:00` only as an end. Split overnight time at midnight. The daily allowance is shared across openings. Zero daily minutes and a closed day are separate controls.

The following fragment belongs inside one profile in the `profiles` object of an exported schema 3 file. Keep every other field intact.

```json
{
  "schedule": {
    "week": {"Saturday": {"minutes": 120, "windows": [{"start":"09:00","end":"11:30"},{"start":"14:00","end":"18:00"}]}},
    "dates": {"2027-01-01": {"minutes": 0, "windows": []}}
  },
  "apps": {"mspaint": 30, "blocks": 0},
  "internetApps": ["chrome"],
  "siteLimits": {"typing.com": 25}
}
```

The `apps` map uses normalized executable names. Zero blocks an app. Remove an entry to remove its daily limit. `internetApps` is independent. Only a Windows administrator may review the exact executable paths on the PC. Daily site budgets use 1–1,440 minutes, counting the site and all subdomains. A budget does not approve a blocked site.

Website, app and internet approvals default to 30 minutes. A parent can choose a preset, 1–1,440 custom minutes, the end of this local day or a lasting rule. Storage requests default to 15 minutes. A shorter grant cannot shorten an existing one. End the timer explicitly to reinstate the saved rule. An outside-hours exception does not override pause or a spent daily budget. Recovery exceptions last at most 60 minutes. A time request adds 15 minutes by default. Same-day bonus choices are 15, 30 and 60 minutes. Installation approval records that an adult is needed and never elevates a child.

## Whole-computer policy

The top-level `computer` object has twelve switches. Health checks read status. Turning a check on or off leaves the corresponding external program and its Windows configuration alone.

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
| `backups` | `true` | Create verified encrypted backups on this PC on a daily schedule and before updates. Existing snapshots and manual recovery remain available when off. |
| `renewCertificate` | `true` | Renew a locally issued HTTPS server certificate when its protected issuing key is available. |
| `notifications` | `true` | Allow individually paired phones to subscribe to alerts. Subscriptions and quiet hours stay local to this PC. |
| `inventory` | `true` | Collect installed products, record changes after the first complete scan and show recent executable names. Disabling inventory pauses collection and hides the current list. Program events stay in history. Activity recording is separate. |

The services still report their own health, worker freshness, storage and browser results, and free disk space. The active recovery administrator is outside the child roster. Keep service credentials, administrator identities, task paths, release verification settings and network configuration local.

## Save rules in a private repository

1. In **Family PC Admin → PC health**, choose **Export settings** and a new file. An export contains schema version 3, `computer`, Everyday rules in `profiles` keyed by enrolled IDs and the `family` configuration. [Family tools](family.md#keep-the-configuration-in-a-private-repository) describes the 18 optional switches per child, profile overrides, budgets, groups and household undo. It includes domain and program names, which can reveal family preferences. Review the IDs and use a private repository.
2. Review the diff and commit only that settings file. The PC has no Git credentials or background Git sync. A parent can continue changing rules offline.
3. On the same enrolled PC, use **Review settings file**. Check the account, current value and proposed value on each row before choosing **Apply changes**. Cancel leaves the rules alone. If another parent saves first, reopen the comparison.

The export omits parent identities, temporary profile switches, category credits, Together sessions, messages, wishes, account display names, Windows SIDs, the device address, pairing data, history, requests, answers, pauses, bonus minutes and temporary permissions. It keeps the IDs assigned at enrollment. Use non-identifying IDs. Applying settings keeps live state where it is still valid. Removing a profile or disabling its switch cancels its temporary activation. A group edit that disqualifies a participant ends the session. Changing the permanent storage rule clears any temporary USB exception. A settings export cannot restore the database. Keep a separate protected PC backup.

### Use the CLI

From an administrator session in the extracted release, point `$store` at the protected store or a private staging copy. Use a new export path. The check validates the file without changing the policy and prints the current revision, a review digest and the per-setting comparison. Keep this output private.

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
$review.comparison | Format-Table -AutoSize
```

To apply the reviewed file to that revision, run the following separately.

```powershell
.\app\FamilyPC.exe apply-settings $store $file $review.revision $review.review
if ($LASTEXITCODE) { throw 'Settings unchanged. Check the file and review the latest policy.' }
```

Exports never overwrite a file. Imports require a complete settings document with the exact enrolled ID set. Unknown fields, duplicate switches, missing options and invalid ranges fail validation. A stale revision or changed reviewed file returns exit code 3 when you supply both values. Re-export and reconcile concurrent edits before retrying. Start with a fresh export when moving to a new settings schema.

Version 0.7.0 accepts older device policies. Complete schema 1 and 2 imports preserve the family settings. Schema 1 also preserves fields introduced by schema 2. Use schema 3 for new exports. Keep all 33 child options, 12 computer settings and the complete feature lists of configured children. Save a protected copy of the earlier policy before an upgrade. Earlier binaries can reject the new fields. Validate the intended release and compatible policy together before any downgrade.
