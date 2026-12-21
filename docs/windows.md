# Install Family PC on Windows

Start with the [pilot checklist](pilot.md). These instructions cover a future installation, test and rollback. Never run them against a live PC just to preview the interface.

Use a 64-bit Windows 11 PC with a reserved private IPv4 address, a local recovery administrator and separate standard accounts for the children. The Windows service package includes the .NET 10 runtime. The parent uses an iPhone on the same trusted home network. Do not forward the dashboard port on the router.

## Prepare privately

1. Build on a development machine with .NET 10 and PowerShell 7. From the checkout run `pwsh -NoProfile -File ops/Build.ps1`. It runs checks and prints an archive location and SHA-256 digest. With Python 3.11 or later, run `dotnet restore --locked-mode` followed by `python3 ops/Stage-Release.py`. Repeat the restore after a version change. Both builders check the Windows runtime files, the shared library version in each dependency manifest and the versions of all three assemblies. They exercise the update verifier on a disposable copy. Both outputs need a separate release-signing step for distribution via the updater. Transfer the archive to an administrator-only folder. Compare `Get-FileHash` on Windows with the originating machine before extracting.
2. In elevated 64-bit Windows PowerShell, run `.\Inspect-PC.ps1 -Computer $env:COMPUTERNAME` in the extracted release. Keep the inventory private. Review local group membership, enforced AppLocker rules, existing filters, Windows updates and the home network profile. Never enroll an administrator, a shared account or an account with administrator rights through a group.
3. Prepare a private configuration folder with the following files. Substitute the actual PC address, time zone, display names and verified Windows SIDs. Use one stable ID per account. Keep the same IDs for upgrades.

**device.json**

```json
{
  "name": "Shared computer",
  "address": "192.168.1.40",
  "host": "192.168.1.40",
  "timeZone": "Eastern Standard Time",
  "enforce": false,
  "children": [{"id":"child-1","name":"Alex","sid":"S-1-5-21-1-2-3-1001"}]
}
```

**control/policy.json**

```json
{
  "revision": 1,
  "computer": {"hardwareStatus":false,"automaticUpdates":true},
  "rules": {
    "child-1": {
      "school": {"minutes":90,"start":"07:00","end":"19:30"},
      "weekend": {"minutes":120,"start":"08:00","end":"20:00"},
      "sites": ["typing.com"],
      "webMode": "approved",
      "shareMode": "signin",
      "blockStorage": true,
      "blockedSites": [],
      "apps": {},
      "options": {"idleLockMinutes":0,"websites":true,"blockIncognito":true}
    }
  }
}
```

The school plan covers Monday through Friday. Time windows stay within a calendar day. Zero minutes blocks use for that day. A pause stays in force across restarts. Extra minutes expire at local midnight and never override a pause or scheduled hours.

See the [settings reference](settings.md) for all child and computer switches. The initial policy above uses defaults for omitted switches. After enrollment, use the administrator's **PC health → Export settings** command to create a complete private settings file. **Review settings file** compares a saved version with the current rules. The iPhone app edits the same controls under **Rules → Child controls** and **Devices → PC options**.

Idle lock starts off. During enforcement, a value from 1 to 240 minutes returns an inactive enrolled child to Windows sign-in. Check resume, lock and switching users locally. Optional hardware status counts devices without opening a camera. For a separate private inventory, add `-IncludeSignInHardware` to the inspection command. This only includes present device descriptions. Windows Hello support requires separate verification.

## Start in preview

Use the reserved LAN address or a stable DNS name that resolves to it on home Wi-Fi. If providing your own certificate, place the passwordless `server.pfx` in the protected configuration folder and use its exact name in `host`. Only the PC needs the private key. The phone needs trusted HTTPS and a route to that LAN address. No VPN or Tailscale client is required on the phone.

The local certificate option generates a dedicated eight-year issuer and a one-year server certificate. The current installer protects the issuer key with a Windows machine-bound key ring in the administrator and SYSTEM-only private folder. Review [Windows key protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest?view=aspnetcore-10.0). Trusting the public issuer affects the whole phone. Restrict administrative access to this PC.

With `renewCertificate` on, the worker checks approximately twice a day. Within 35 days of expiry it can renew the local certificate for the same host under the same issuer. The dashboard checks for replacement on new TLS handshakes at most every 15 seconds and retains the last working certificate on loading errors. The worker leaves externally supplied certificates and older installations without an issuer key for manual renewal. Check **Local HTTPS** ahead of issuer expiry or a change of LAN name.

```powershell
$computer = $env:COMPUTERNAME
$config = 'C:\Private\FamilyConfig'
.\app\FamilyPC.exe validate $config
.\Install.ps1 -Computer $computer -Config $config -CreateLocalCertificate
```

Omit the last switch when supplying server.pfx. The installer creates versioned program directories, three services and a companion launch entry for child sign-in and limited per-child recovery tasks. Those tasks can reopen the visible child dashboard in an existing interactive session. They store no passwords. None of the services needs an interactive administrator session.

| Windows service | What it does |
| --- | --- |
| FamilyPCWorker | Starts automatically as LocalSystem, meters the physical console, applies rules and writes SQLite. |
| FamilyPC | Starts automatically after a short delay as a virtual service account. Hosts the HTTPS dashboard on the home address at port 8443. Its firewall rule is restricted to the private interface and local subnet. |
| FamilyPCMaintenance | Starts automatically after a short delay as LocalSystem. Supervises signed updates and interrupted upgrade recovery. Without updates.json it waits for configuration. |

Windows recovery actions request restarts after 10, 30 and then 60 seconds on failures. Intentional service stops are respected. See [Microsoft’s Windows service guidance](https://learn.microsoft.com/en-us/dotnet/core/extensions/windows-service) for failure handling. Keep the dashboard on the private network.

**Preview collects activity by default.** Explain this to the family first. To start without recording, set `options.activity` to `false` for each child before enrollment. The worker notifies children when recording is on. The companion shows a tray icon. Only enrolled accounts contribute usage. If `webHistory` is enabled, also explain site history and whether addresses and titles are saved before connecting the extension. Preview leaves browser and time controls inactive. An already running user should sign out and sign in again to start the companion.

## Pair the phone

1. With the local certificate option, privately transfer only the public `C:\ProgramData\FamilyPC\FamilyPC.cer` to the iPhone. Compare its SHA-256 fingerprint with the installer output over a trusted channel before installation. Never transfer server.pfx. Installing a trusted root affects the whole phone. Follow [Apple’s certificate trust instructions](https://support.apple.com/en-us/102390) and remove the profile when retired. Never ignore a certificate warning.
2. In Safari, open the printed HTTPS URL and use Share → Add to Home Screen → Open as Web App. Open the saved app before pairing. [Apple’s Home Screen guide](https://support.apple.com/guide/iphone/iphea86e5236/ios) covers this flow.
3. On Windows, open **Family PC Admin → PC health → Parents & phones**. Create a named parent, select the name and issue a pairing code. Enter it directly in the saved app. Repeat separately for another parent. Each has full controls. You can also assign previously paired phones here.

With one parent on file, an elevated administrator can also issue a code for that parent from the command line. On a new PC this command creates a parent named **Parent**. With multiple parents, choose one in the Windows dashboard. A previously paired phone without an assigned parent needs that assignment before it can open the dashboard.

```powershell
$root = "$env:ProgramData\FamilyPC"
$release = (Get-Content "$root\current.txt" -Raw).Trim()
& "$release\FamilyPC.exe" pair $root
```

Each code works once for ten minutes. A new code replaces a previous unused code. Pairing grants parent access for 90 days. The PC accepts up to eight paired devices. Use **Parents & phones** on Windows to review or revoke a lost phone. Removing a parent revokes their assigned devices. The phone dashboard can sign out only its own pairing. It cannot create or edit parent identities.

The Home Screen app caches only a versioned set of icons, scripts, styles and interface assets. Pairing, reports, controls and Live View require the PC to be reachable. A replacement interface downloads in the background. The app waits for a quiet moment with no open dialog, Live View, active form or pairing code before reloading. The offline screen offers a retry when home Wi-Fi returns.

### Opt in to phone alerts

On the paired Home Screen app, open **Devices → Phone alerts**. With **PC options → Phone alerts** on, choose the categories, detail level and quiet hours, tap **Enable alerts**, accept the device prompt, then use **Send a test alert**. Verify an actual notification and tap it on home Wi-Fi. The demo never subscribes. Apple documents [Web Push for Home Screen apps](https://webkit.org/blog/13878/web-push-for-web-apps-on-ios-and-ipados/) and [notification delivery](https://developer.apple.com/documentation/usernotifications/sending-web-push-notifications-in-web-apps-and-browsers).

If the phone reports **Subscription expired**, tap **Enable alerts** to replace the old subscription, then send another test. The PC rejects reuse of a known expired address. This also covers the case where the browser still has a local copy after the push service [expires a subscription](https://www.rfc-editor.org/rfc/rfc8030#section-7.3). The [Push API](https://www.w3.org/TR/push-api/#subscription-deactivation) requires a new endpoint for a new subscription.

Each paired installation has its own preferences. A weekly digest reminder needs both the per-child digest switch and the per-phone opt-in. The reminder contains an event number. The authenticated dashboard resolves the child and previous completed week on the PC. Requests, reminders, expiration and health alerts are on by default after opt-in. Decisions, blocks and program changes are optional. Quiet hours follow the PC time zone, including overnight ranges. A deliberate test can arrive during quiet hours. Ordinary alerts older than twelve hours are skipped. Turning off PC alerts pauses delivery. Re-enabling through the dashboards or a settings import skips events from the muted interval. Editing preferences on the same subscription keeps the queue and retry schedule. Each event has its own retry count. Turning a temporary permission into a permanent allowance does not send a revocation. Removing a pairing stops future delivery to that pairing.

The LAN dashboard stays private. Web Push requires outbound internet from the PC and phone to the browser’s push service. The PC encrypts messages with [Web Push encryption](https://www.rfc-editor.org/rfc/rfc8291) and identifies the sender using [VAPID](https://www.rfc-editor.org/rfc/rfc8292). Detailed messages can display a child’s name and a domain or application on the lock screen. URLs, page titles, replies and screen images are excluded. Disable detail to receive a generic prompt. Provider acceptance is a delivery attempt. The permanent inbox on the PC remains authoritative if delivery is delayed or unavailable.

## Live View

Under **Rules → Live View** choose a separate mode for each child. The same setting is available in Family PC Admin.

| Mode | On the PC |
| --- | --- |
| Once per sign-in (`signin`, default) | In **My time**, choose a display and select **Share for this sign-in**. No new invitation appears for each visit. The visible sharing bar shows when a parent is watching and includes **Stop sharing**. |
| Ask every time (`ask`) | The child can choose a display or decline each invitation. Unanswered invitations expire after 45 seconds. |
| Off (`off`) | The dashboard cannot open a view. |

Use **Today → Live View** from one paired phone at a time. Rotate the phone or zoom to read. Detail favors legibility, Auto adapts to the connection and Data saver reduces traffic. Each visit is limited to ten minutes. The viewer closes when the app goes into the background. A lost connection times out after seven seconds without a request. Locking, switching users, changing the display or using the Stop control ends permission.

The Windows companion shares one selected monitor on an enrolled standard account. It excludes administrator sessions and secure desktops. A visible monitor can include notifications and private material, so close anything sensitive before sharing. Frames pass in memory over the paired HTTPS connection. Family PC has no microphone, camera, remote input, recording or frame archive. The usage database keeps time, app names and any enabled website history separately.

## Verify coverage before retiring another filter

Use the full [pilot checklist](pilot.md) and keep the results private. Collect evidence for each installed client and each child profile.

| Check | What to verify |
|---|---|
| Recovery | An unmonitored administrator can sign in locally. Independent remote administration works after reboot. |
| Privacy | Children see the notice and tray icon. Confirm only enrolled accounts contribute usage, with app names and durations. Verify the lock screen, another user and the administrator cannot be viewed. |
| Live View | Try decline, an approved display, Stop, lock, switch users and disconnecting the phone. Verify a visible status during viewing and that permission ends when expected. |
| Time | Switch accounts, lock the screen and leave it idle. Confirm the right child's timer advances only on the active physical console. |
| Controls | After enabling enforcement, test a short schedule, a pause, resume and bonus. Disconnect returns to sign-in with work preserved. Repeated sign-in while blocked may briefly show the desktop before the next five-second check. |
| Apps | Set a foreground limit for a test program. Confirm it minimizes, then remove the limit. If the companion stops, the phone should flag the missing connection. |
| Browsers | Check effective URLBlocklist and URLAllowlist values in edge://policy and chrome://policy in each child's actual profile. Test allowed and disallowed navigation, including subdomains and embedded content. A written registry value is not proof of browser enforcement. |
| Chrome requests | Optionally [connect the child request popup](chrome.md). Check PC health, then open the popup and verify that a test request reaches the correct family inbox. Verify site blocking with the popup closed. |
| Chrome Incognito | With the restriction enabled during enforcement, check that chrome://policy shows [IncognitoModeAvailability](https://chromeenterprise.google/policies/incognito-mode-availability/) set to 1 with status OK for each enrolled child. Restart Chrome, try Ctrl+Shift+N and verify the administrator remains unaffected. Check Guest mode and other browsers separately. |
| Other clients | Review other browsers, installed web wrappers and networked applications. Use Windows application control where stronger launch restrictions are needed. Do not remove an existing filter until all required paths are covered. |
| Continuity | Restart the PC with the phone disconnected. Confirm services, policy and day totals return. Connect from home Wi-Fi and check Devices. |

Enforcement is enabled only from an elevated PC session. Use the scripts in the extracted release.

```powershell
.\Set-Mode.ps1 -Computer $computer -Mode Enforce
```

## Identify the signed-in child

Activity is attributed to the enrolled Windows account. A person taking over an unlocked session inherits that account's budget. Encourage each child to lock the PC with Win+L before switching users.

The optional inspection report lists present cameras, imaging devices and sensors under `signInHardware` using [Get-PnpDevice](https://learn.microsoft.com/en-us/powershell/module/pnpdevice/get-pnpdevice). It never opens a camera. A scanner can also appear under imaging devices. A device name alone cannot confirm facial sign-in support.

On the PC, check **Settings → Accounts → Sign-in options → Facial recognition** for each account. [Windows Hello face sign-in](https://learn.microsoft.com/en-us/windows-hardware/design/device-experiences/windows-hello-face-authentication) requires a compatible infrared camera. On supported hardware, review [Windows presence sensing](https://support.microsoft.com/en-gb/windows/privacy/managing-presence-sensing-settings-in-windows-11) and verify whether leaving the desk actually locks the session. Display power and computer sleep are separate settings. Family PC does not capture faces or infer who is in the room.

## Recovery and updates

Chrome Incognito is blocked by default for enrolled children during enforcement. To release the restriction for an individual child, turn off **Block Chrome Incognito**. Website filtering has a separate switch. Family PC preserves pre-existing settings and reports a conflict for incompatible values or URL exceptions. Check the effective machine and user policies, including IncognitoModeUrlAllowlist. Switching to preview stops new writes. The restore script clears only marked Incognito and Guest restrictions whose values still match.

For an immediate return to preview, run the following as the recovery administrator. Restore browser policies while the child's hive is loaded. Switch users without signing out if needed. Restore operates only on browser keys marked as owned by Family PC. Check for policies added later by another administrator before proceeding.

```powershell
.\Set-Mode.ps1 -Computer $computer -Mode Preview
.\Restore-Browsers.ps1 -Computer $computer -WhatIf
.\Restore-Browsers.ps1 -Computer $computer
```

To upgrade manually, verify the archive at its destination, then run `.\Update.ps1 -Computer $computer` in the new extracted release. It stages a separate release, validates existing policy and checks dashboard and database health after switching. On failure it attempts to restore the previous service paths. Run `.\Update.ps1 -Computer $computer -Rollback` to revert a successful upgrade. The companion reloads at a safe opportunity when it has no focus, draft or sharing session, or at the next sign-in. Reopen an existing admin window to use its replacement. When backups are enabled, the incoming reader first creates and verifies a local snapshot. Version 0.6 can migrate an older database copy without changing the live source. It keeps protection details, optional program alerts and individual retry identifiers separate from the earlier worker’s JSON formats. Activation blocks competing policy edits. A manual rollback validates the previous executable against the current settings first. Do not force an incompatible rollback or assume a binary rollback also restores settings or activity.

### Signed automatic updates

**PC options → Automatic updates** controls automatic checks and activation. Switching it off keeps interrupted-update recovery and manual updates available. Changes to the release repository, verification key and maintenance window require local administrator access to the protected update configuration.

The publishing computer holds the signing key. Use a new protected directory outside the source tree for the first key only. Replace `owner/repository` with the public GitHub repository. The release executable can generate the key or sign a locally built archive.

```sh
dotnet src/FamilyPC/bin/Release/net10.0/FamilyPC.dll release-key "$publisher" owner/repository
dotnet src/FamilyPC/bin/Release/net10.0/FamilyPC.dll sign "$publisher" "$archive"
```

Transfer only `updates.json` into the private enrollment folder before installation. Verify the public key independently. Keep `signing.pem` offline when unused and maintain a secure backup. For an existing installation an administrator can put the verified settings under the protected ProgramData store. Removing that settings file suspends new feed checks. Recovery of a previously interrupted switch is independent.

For each new release, increment the three-part version, rebuild the archive and sign it using the matching build. The signing command verifies the metadata and inspects the extracted package. A published stable release tagged `vX.Y.Z` must contain `FamilyPC-win-x64.zip`, `family-pc-release.json` and `family-pc-release.sig`. Keep the SHA-256 file alongside the archive for manual transfer. A commit to the main branch alone does not distribute an update. The release signature covers the package metadata and digest. It is separate from Windows Authenticode and extension signing.

The supervisor checks the latest stable metadata every four hours with no GitHub account on the PC. The default window is **2–5 am in the configured PC time zone** after **ten uninterrupted quiet minutes**. Set `startHour`, `endHour` and `quietMinutes` in the trusted settings to change it. The hour range includes its start and excludes its end. An overnight range may cross midnight. Equal hours are invalid.

An unlocked session, an unverified session state, active SSH sessions detected by the local process checks, recent phone activity or a stale worker report defer activation. A long observation gap resets the quiet timer. Before switching, the supervisor verifies the signed offer again, checks the archive and repeats activity checks. It restarts Family PC services without rebooting Windows. An exclusive lock serializes activation, rollback and enforcement changes. A protected journal allows the recovery supervisor to restore the previous version after interruption. The new worker refreshes that supervisor after startup.

An incoming 0.7 worker must identify the active release, process and policy revision. The supervisor checks a fresh report from that worker for every enrolled child. During enforcement it checks enabled launch and network protections even before sign-in. Browser and storage checks can wait for an unloaded profile. A signed-in child’s required companion and open Chrome reporting must be healthy. A session failure or an unresolved protection report prevents acceptance. This checks local receipts. Recheck real behavior on the PC after a change.

Inspect **Devices → PC health** or the native **PC health** tab after an update. A failed or rolled-back version is held to avoid retry loops. Publish a newer signed version to resume automatic upgrades. If recovery continues to fail, preserve the journal and database, check available disk space, Windows Event Viewer and the service paths before intervening.

### Back up and restore on the PC

With **PC options → Local backups** on, the worker takes an initial snapshot when it finds the database, then aims for a verified copy after 02:00 local time on each new day. It retries missed runs. The snapshot uses SQLite’s online backup API, includes the stable settings and enrollment mapping, and encrypts chunks with the protected local key ring. Verification decrypts the copy, checks the enrollment, validates settings and runs SQLite integrity checks. No phone credentials, pairing records, executable approvals or signing material are exported. Keep the machine key ring intact.

The live SQLite database has **no time-based retention limit**. Only the encrypted snapshots rotate. Rotation keeps up to 14 daily, 8 weekly and 12 monthly representatives, with overlapping copies counted once. Pre-restore safety copies are kept separately. Check **Local backup** and **Free disk space**. Low space can stop a backup or restore before staging. Free space without deleting history. PC-only backups cannot recover from loss of the drive or the Windows machine keys.

From the matching extracted package in elevated PowerShell, create or inspect a snapshot locally. Verification is read-only with respect to the live history.

```powershell
.\Backup.ps1 -Computer $computer -Action Create
.\Backup.ps1 -Computer $computer -Action List
$snapshot = Read-Host 'Verified snapshot ID'
.\Backup.ps1 -Computer $computer -Action Verify -Snapshot $snapshot
.\Backup.ps1 -Computer $computer -Action Restore -Snapshot $snapshot -ReplaceHistory -WhatIf
```

**Restoring replaces all usage, request and event history with the selected snapshot.** Perform a drill on a disposable installation first. Review the ID and scope. Add `-IncludeSettings` if permanent rules also need to be restored. Omit `-WhatIf` only for an intended restore. The script pauses the dashboard and worker during replacement and restarts them afterwards. It serializes with updates. A healthy original gets a verified safety copy. Damaged originals are quarantined locally. Keep the returned safety ID for undo. Recovery resumes a pending journal at startup. Check totals, approved apps, settings and pairings afterward. The restored event log does not re-send historical notifications.

For an issuer rotation, use a maintenance window with both the worker and dashboard stopped. Preserve `server.pfx`, `FamilyPC.cer` and `private\issuer.bin` together in a protected local recovery folder. Without moving the key ring, move the old certificate files and issuer key aside, then use `FamilyPC.exe certificate` with the absolute store path to generate the replacement. Verify trust and the new fingerprint before removing old trust from each phone. If validation fails, restore the complete original set. Never put this material in Git.

## Boundaries

The worker measures the physical console and foreground program. RDP usage is outside this meter. The two-second companion poll and five-second session sample are approximate. The worker commits hourly totals, browser seconds and a current summary transactionally in SQLite, typically every 15 seconds. It does not backfill long gaps as activity. The phone reports stale data after 35 seconds. History stays on the PC indefinitely. Optional [Chrome reporting](chrome.md) adds separate page visits with domains and optionally URLs and titles.

The default clock counts recent input or detected foreground playback. Configure the input threshold, warning interval and mode in **Child controls**. Input-only and unlocked-session modes are available. Audio state is a playback hint. Test muted video and applications with separate playback processes. Idle lock uses real input independently. At a daily cutoff, the worker can submit one pending time request for the day before returning the child to sign-in. The parent can approve it from either dashboard without unlocking the child session.

The worker can request a visible dashboard restart after approximately 10, 30, 65 and 100 seconds offline. In Enforce, when activity, app limits and required companion are enabled, two minutes without its signal requests a return to sign-in. A parent can issue a short recovery exception. A missing companion prevents foreground minimization and reliable attribution while it is absent.

Web controls write per-user policies for managed Chrome and Edge. Specific exceptions can override broader rules. [Microsoft’s Edge policy reference](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-browser-policies/urlblocklist) documents limitations including Microsoft-signed-in profiles. Allowlisting a site includes subdomains over HTTPS. Already-loaded pages, background processes, other apps and other browsers need separate consideration.

## Native controls and requests

Use [Family tools](family.md) from **Today** to set up profiles, schedule changes, apply vacation rules, manage category and shared time, message a child, review restrictions and compare changes. For the phone use **Rules → Family tools**. The new features start disabled. The child opens **My day** from **My time** when enabled.

The web dashboard keeps read-only access to the reporting database. It forwards paired edits and messages through a local Windows pipe to the worker. The worker verifies the current phone assignment and policy revision before writing. A stale or revoked edit fails. Do not grant the dashboard account write permissions on the reports directory.

The Start menu entry **Family PC Admin** opens the native Windows dashboard after an administrator elevation prompt. Its local controls work without the phone. It reads the same protected settings as the dashboard and uses an exclusive write lock plus a revision check to avoid overwriting a phone edit. The **Programs** tab and phone inventory distinguish installed products, observed executables and locally reviewed names. The optional scan checks Windows uninstall listings and available package records roughly every five minutes and when the catalog changes. A product may link to a reviewed executable when its Windows icon path matches exactly or its installation directory has one reviewed executable. Profile entries cannot establish links. Display text, icon references and uninstall commands never grant access or run programs.

**Program changes** shows installation, update and removal differences in the shared computer and selected child profile lists. The time shown is when the worker detected a difference. The first complete scan of each source establishes its baseline. Unloaded profiles, incomplete lists and scans after collection resumes cannot report mass removals. PC-wide events appear once, without attribution to a child. Search by program, publisher or version on either parent dashboard. **Phone alerts → Program changes** is optional on each phone. Tapping a program alert on home Wi-Fi opens that specific change, including shared computer events. The link contains the local event number. The paired app fetches the details directly from the PC when available. A notification waits for an open form or Live View to close.

A missing reviewed file, an incomplete machine list or a scan more than 12 minutes old appears in PC health. Signed-out profiles may be partial. A short-lived install between polls, software without a Windows registration and portable or per-user software can be absent. Use Windows Settings as the administrator to remove software.

For enrolled children, **My time** shows time left, scheduled hours, websites, app limits, removable-storage rules and requests. Closing the window leaves the visible tray icon available. The companion communicates with the worker over a local pipe restricted to that child's SID. It cannot select a different child's profile. A child can ask for extra time, a website, a temporary app exception, internet for an app, 15 minutes of removable storage, or help installing a program.

Both parent dashboards display history in the PC’s configured time zone. If the phone cannot resolve the zone, the timestamp is marked UTC. Extra-time, profile, category and Together requests close at midnight in the PC’s configured time zone, including short and long daylight-saving days. A previous day’s request stays in history and cannot award time today. A pending request for a site, program or other permission stays open. To give extra time after a site reaches its limit, choose a timer. **Add to approved sites** saves an HTTPS allowance with daily limits intact.

The parent can approve or decline on Windows or on the phone. The dashboard polls while open. After 15 minutes, a reminder moves the request back up the inbox. Subscribed parents can receive a Web Push alert. The child can review the reply, pending items and their earlier requests. A duplicate request opens the pending one. A child can submit up to eight pending requests and sixteen in a rolling hour. At the daily cutoff, the worker can add one time request even if the inbox is full. If a time request is already pending it reuses that request and records the cutoff once. Installation approval means a parent agreed to take care of it. An adult still selects, verifies and runs the actual installer. Approving an app limit does not override a separate AppLocker denial.

## Windows application control

Regular program control and installer blocking do not prove an offline-only desktop. [Exemptions at cutoff](family.md#how-time-works) need a separate, administrator-reviewed policy. The worker reads the [effective AppLocker policy](https://learn.microsoft.com/en-us/powershell/module/applocker/get-applockerpolicy?view=windowsserver2025-ps) and checks for [enforced denials and exact exceptions](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/applocker/understanding-applocker-rule-behavior) scoped to that child's SID. A broad exception, unrecognized path, missing rule collection or unconfirmed network restriction sends the session back to sign-in at cutoff. No rule is generated from the exemption flag.

The standard installer does not modify AppLocker. Use the separate policy tool only on a supported standalone PC. Review the effective policy, preserve recovery access, inspect user-writable locations and test normal school software. See [Microsoft’s AppLocker requirements](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/applocker/requirements-to-use-applocker). Manual AppLocker policy is independent of the time-limit preview switch. A reviewed `-FollowSettings` template uses the Family PC mode and each child’s program-control switch.

```powershell
.\Application-Control.ps1 -Computer $computer -Action Plan
```

Plan writes a proposed local policy, its checksum and the current local and effective policy under the protected store. The optional BlockedPrograms array names additional executables in Program Files to deny for the enrolled children. The generator keeps existing rules. For an empty collection it preserves the previous unrestricted default for other accounts and adds explicit denials for children. The proposed rules cover Windows Installer packages, scripts, the Microsoft Store, Desktop App Installer and executables outside Windows and Program Files, with extra denials for temporary folders. Check user-writable subdirectories, packaged apps, embedded browsers, interpreters and any software that can install its own extensions. This baseline cannot guarantee that every kind of installation is covered.

For a clean PC, review the XML and supply the printed digest as ReviewedSHA256 to the Audit action first. Review the resulting AppLocker logs. Generate and review a fresh Plan before selecting Enforce. The generator refuses to downgrade existing controls to audit or to enable unrelated audit rules. Existing rules that prevent audit require separate review in a test environment. Validate both chosen child accounts and the unrestricted recovery administrator. Keep the original policy backup. The Restore action refuses to overwrite independent changes. It leaves the Application Identity service running.

When the worker follows reviewed rules it compares the local result and the [effective Group Policy rules](https://learn.microsoft.com/en-us/powershell/module/applocker/get-applockerpolicy?view=windowsserver2025-ps) against its selected child rules, including account, enforcement mode, conditions and exceptions. A mismatch reports a protection issue. An unchanged selection is rechecked without rewriting it. This comparison covers Family PC rules from local Group Policy. The Windows cmdlet cannot account for separate AppLocker CSP policies. Verify results with actual child and administrator sessions.

[Microsoft AppLocker rule behavior](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/applocker/understanding-applocker-rule-behavior) explains why explicit denials take precedence. Verify actual launches after policy refresh and reboot.

For an administrator-reviewed template, use **Programs → Local Windows setup → Windows launch policy**. The equivalent CLI sequence for a previously reviewed plan is below. Use the second plan only after verifying the first audit. Substitute each reviewed digest yourself.

```powershell
.\Application-Control.ps1 -Computer $computer -Action Audit -ReviewedSHA256 $auditDigest
.\Application-Control.ps1 -Computer $computer -Action Plan
.\Application-Control.ps1 -Computer $computer -Action Enforce -FollowSettings -ReviewedSHA256 $enforcementDigest
```

The worker can select only reviewed child accounts and local executable paths. Turning off the last controlled child restores the previous template baseline in follow mode. The standalone `Enforce` action without `-FollowSettings` remains manual until explicitly restored. Review policy drift, application paths, roster or service errors locally. Foreground limits can minimize existing windows. AppLocker affects subsequent launches. A time grant cannot remove an unrelated Windows denial.

## Approve internet programs separately

1. As administrator open **Programs → Local Windows setup → Approved executables**. Select the actual adult-installed executables under Program Files. Save only paths you trust. Check helpers and multiple versions sharing an executable name. The catalog is kept on this PC. A phone cannot authorize an arbitrary path.
2. Review the proposed number of approved paths for each child. Set the approved internet names in the family rules. Turn on local network authorization only after verifying those mappings. **An empty list blocks new connections for that child when enabled.** A program can remain usable offline.
3. In Enforce, `internetControl` installs per-account Windows Filtering Platform rules at the IPv4 and IPv6 connect layers. Family PC permits reviewed paths in its own sublayer and otherwise blocks connection attempts attributed to that child. App limits can temporarily remove a network approval. These filters can affect LAN connections as well as the internet. Other firewall rules still apply. See [Windows filter arbitration](https://learn.microsoft.com/en-us/windows/win32/fwp/filter-arbitration).
4. Confirm the displayed policy, both address families, actual child access and unaffected administrator connectivity. A registration check compares filter identifiers, layers, enabled state, action and condition count. It cannot prove traffic behavior. Existing connections, services acting for another user and already-open pages need device tests. Network rules can persist if the worker stops. Use the [recovery checklist](pilot.md) before enabling them.

## Storage, sleep and administrative access

Enforcement applies the Windows per-user **All Removable Storage classes** policy to enrolled accounts by default. It covers more than USB flash drives, including other removable storage classes. Keyboards and mice are outside its scope. The worker leaves a pre-existing setting under another administrator's control. Check for policy conflicts, already-open files and devices that Windows classifies as fixed disks. Test read and write after sign-in, unplug and reconnect, and test the end of a temporary grant. A timer changing the registry cannot guarantee immediate disconnection of an already-open volume. See [Microsoft removable storage policy](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-removablestorage).

The separate Set-DesktopPower.ps1 tool takes a Computer parameter. Its WhatIf switch previews disabling automatic sleep and hibernation on AC for the active power plan. It saves the original timeouts for its Restore switch. It leaves the screen, lock timer and battery settings alone. A manual shutdown or power loss can still interrupt administration.

Every minute, diagnostics run separately from the five-second enforcement loop. A stalled check displays a warning and never starts a second inspection in parallel. The worker checks Windows service startup, AC timeouts, AppLocker collection flags, disk space and current inventory. For SSH it compares the [service process](https://learn.microsoft.com/en-us/windows/win32/api/winsvc/nf-winsvc-queryservicestatusex) with [IPv4 and IPv6 listener ownership](https://learn.microsoft.com/en-us/windows/win32/api/iphlpapi/nf-iphlpapi-getextendedtcptable) on the configured port. A loopback listener alone is insufficient. For Tailscale it runs the installed [local status command](https://tailscale.com/kb/1080/cli) with `--json --peers=false`, a four-second timeout and a bounded reply. Offline status, service health warnings and a device key expiring within seven days need attention. Reports omit network addresses, peer names and raw status text. Independently verify key-based login and the tailnet rules from the designated admin workstation after a cold boot. Never expose the dashboard or port 22 through an internet-facing router.

For optional ownership and startup checks, place `checks.json` alongside `device.json` in the private configuration. Use the actual SID of an enabled local administrator outside the child roster. Both local scheduled-task paths are optional. The example names are placeholders.

```json
{
  "adminSid": "S-1-5-21-1-2-3-1000",
  "codexTask": "\\Family\\Codex",
  "adminTask": "\\Family\\Administrator",
  "sshPort": 22,
  "confirmationHours": 168
}
```

The worker rechecks the selected local SID, disabled and lockout flags, and local administrator membership with [Windows account information](https://learn.microsoft.com/en-us/windows/win32/api/lmaccess/nf-lmaccess-netusergetinfo) and [local group membership](https://learn.microsoft.com/en-us/windows/win32/api/lmaccess/nf-lmaccess-netusergetlocalgroups). It then checks the owner of running Codex processes, configured task identity, boot triggers and last task results. It reports automatic desktop logon separately. The PC health command prints a local JSON snapshot.

```powershell
$root = "$env:ProgramData\FamilyPC"
$release = (Get-Content "$root\current.txt" -Raw).Trim()
& "$release\FamilyPC.exe" health $root
```

### Confirm remote support

With a valid `checks.json`, the corresponding health switches also show dated confirmations for SSH and Codex. Set `confirmationHours` to 0 to disable these reminders, or 1–720 hours to set their lifetime. The default is 168 hours. `sshPort` controls the inspected listener only. It defaults to 22. Keep the actual listener and access policy aligned independently.

During a successful SSH login as the configured administrator, use the installed executable in that Windows session. In a separate attended [Codex Remote](https://learn.chatgpt.com/docs/developer-commands?surface=cli) test, verify that a request reaches the designated PC and have the agent run the second command as the same administrator. Run each only in its corresponding session.

```powershell
$root = "$env:ProgramData\FamilyPC"
$release = (Get-Content "$root\current.txt" -Raw).Trim()
& "$release\FamilyPC.exe" confirm-access ssh $env:COMPUTERNAME
# In the separate Codex Remote test, resolve $release again.
& "$release\FamilyPC.exe" confirm-access codex $env:COMPUTERNAME
```

SSH confirmation checks the local service, current administrator and remote session environment. Codex confirmation is an administrator's attestation after testing a real remote request. The local process and account checks remain independent. The resulting timestamp is stored under the protected private PC folder with the configured account, service start time and applicable port. A missing process, process restart, different account or port, clock reversal or expired confirmation requires another test. A confirmation records prior success. It cannot guarantee current routing, effective tailnet grants, remote authentication or service availability.

The checks never launch Codex, sign in an administrator, change sleep settings, enroll Tailscale, start SSH or modify external tasks. Set up any of those independently.
