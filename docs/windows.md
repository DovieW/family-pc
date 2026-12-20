# Install Family PC on Windows

Use a 64-bit Windows 11 PC with a reserved private IPv4 address, a local recovery administrator and separate standard accounts for the children. The Windows service package includes the .NET 10 runtime. The parent uses an iPhone on the same trusted home network. Do not forward the dashboard port on the router.

## Prepare privately

1. Build on a development machine with .NET 10 and PowerShell 7. From the checkout run `pwsh -NoProfile -File ops/Build.ps1`. It runs checks and prints an archive location and SHA-256 digest. Transfer the archive to an administrator-only folder. Compare `Get-FileHash` on Windows with the originating machine before extracting.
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

Use an existing trusted certificate where available. Place its passwordless server.pfx in the protected configuration folder and use its DNS name in host. Ensure that name resolves to the reserved LAN address. Only the PC needs the private key. If no certificate is available, the optional local certificate command generates a dedicated issuer and a one-year server certificate. It discards the issuer key. Switching the LAN address or renewing this local certificate requires pairing the new certificate trust with the phone.

```powershell
$computer = $env:COMPUTERNAME
$config = 'C:\Private\FamilyConfig'
.\app\FamilyPC.exe validate $config
.\Install.ps1 -Computer $computer -Config $config -CreateLocalCertificate
```

Omit the last switch when supplying server.pfx. The installer creates versioned program directories, three services and a companion launch entry for child sign-in. None of the services needs an interactive administrator session.

| Windows service | What it does |
| --- | --- |
| FamilyPCWorker | Starts automatically as LocalSystem, meters the physical console, applies rules and writes SQLite. |
| FamilyPC | Starts automatically after a short delay as a virtual service account. Hosts the HTTPS dashboard on the home address at port 8443. Its firewall rule is restricted to the private interface and local subnet. |
| FamilyPCMaintenance | Starts automatically after a short delay as LocalSystem. Supervises signed updates and interrupted upgrade recovery. Without updates.json it waits for configuration. |

Windows recovery actions request restarts after 10, 30 and then 60 seconds on failures. Intentional service stops are respected. See [Microsoft’s Windows service guidance](https://learn.microsoft.com/en-us/dotnet/core/extensions/windows-service) for failure handling. Keep the dashboard on the private network.

**Preview collects activity by default.** Explain this to the family first. To start without recording, set `options.activity` to `false` for each child before enrollment. The worker notifies children when recording is on. The companion shows a tray icon. Only enrolled accounts contribute usage. Preview leaves browser and time controls inactive. An already running user should sign out and sign in again to start the companion.

## Pair the phone

1. With the local certificate option, privately transfer only the public `C:\ProgramData\FamilyPC\FamilyPC.cer` to the iPhone. Compare its SHA-256 fingerprint with the installer output over a trusted channel before installation. Never transfer server.pfx. Installing a trusted root affects the whole phone. Follow [Apple’s certificate trust instructions](https://support.apple.com/en-us/102390) and remove the profile when retired. Never ignore a certificate warning.
2. In Safari, open the printed HTTPS URL and use Share → Add to Home Screen → Open as Web App. Open the saved app before pairing. [Apple’s Home Screen guide](https://support.apple.com/guide/iphone/iphea86e5236/ios) covers this flow.
3. From an elevated administrator session on the PC issue a short-lived code. Type it directly into the phone.

```powershell
$root = "$env:ProgramData\FamilyPC"
$release = (Get-Content "$root\current.txt" -Raw).Trim()
& "$release\FamilyPC.exe" pair $root
```

Each code works once for ten minutes. A new code replaces a previous unused code. Pairing grants full parent control of all enrolled children for 90 days. Under Devices, select a phone to revoke it. Up to eight phones are remembered. If a phone is lost, stop the dashboard and move the protected control/phones.json out of its folder to revoke all devices, then restart the dashboard and pair again.

The Home Screen app caches only a versioned set of icons, scripts, styles and interface assets. Pairing, reports, controls and Live View require the PC to be reachable. A replacement interface downloads in the background. The app waits for a quiet moment with no open dialog, Live View, active form or pairing code before reloading. The offline screen offers a retry when home Wi-Fi returns.

## Live View

Under **Rules → Live View** choose a separate mode for each child. The same setting is available in Family PC Admin.

| Mode | On the PC |
| --- | --- |
| Once per sign-in (`signin`, default) | In **My time**, choose a display and select **Share for this sign-in**. No new invitation appears for each visit. The visible sharing bar shows when a parent is watching and includes **Stop sharing**. |
| Ask every time (`ask`) | The child can choose a display or decline each invitation. Unanswered invitations expire after 45 seconds. |
| Off (`off`) | The dashboard cannot open a view. |

Use **Today → Live View** from one paired phone at a time. Rotate the phone or zoom to read. Detail favors legibility, Auto adapts to the connection and Data saver reduces traffic. Each visit is limited to ten minutes. The viewer closes when the app goes into the background. A lost connection times out after seven seconds without a request. Locking, switching users, changing the display or using the Stop control ends permission.

The Windows companion shares one selected monitor on an enrolled standard account. It excludes administrator sessions and secure desktops. A visible monitor can include notifications and private material, so close anything sensitive before sharing. Frames pass in memory over the paired HTTPS connection. Family PC has no microphone, camera, remote input, recording or frame archive. The usage database keeps time and app names separately.

## Verify coverage before retiring another filter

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

Chrome Incognito is blocked by default for enrolled children during enforcement. To release the restriction for an individual child, turn off **Block Chrome Incognito**. Website filtering has a separate switch. Family PC preserves pre-existing settings and reports a conflict for incompatible values or URL exceptions. Check the effective machine and user policies, including IncognitoModeUrlAllowlist. Switching to preview stops new writes. The restore script clears only a Family PC-owned Incognito restriction that still has the disabled value.

For an immediate return to preview, run the following as the recovery administrator. Restore browser policies while the child's hive is loaded. Switch users without signing out if needed. Restore operates only on browser keys marked as owned by Family PC. Check for policies added later by another administrator before proceeding.

```powershell
.\Set-Mode.ps1 -Computer $computer -Mode Preview
.\Restore-Browsers.ps1 -Computer $computer -WhatIf
.\Restore-Browsers.ps1 -Computer $computer
```

To upgrade manually, verify the archive at its destination, then run `.\Update.ps1 -Computer $computer` in the new extracted release. It stages a separate release, validates existing policy and checks dashboard and database health after switching. On failure it attempts to restore the previous service paths. Run `.\Update.ps1 -Computer $computer -Rollback` to revert a successful upgrade. The companion reloads at a safe opportunity when it has no focus, draft or sharing session, or at the next sign-in. Reopen an existing admin window to use its replacement. This switch changes executables only. Future database migrations must preserve rollback compatibility or supply their own restore plan.

### Signed automatic updates

**PC options → Automatic updates** controls automatic checks and activation. Switching it off keeps interrupted-update recovery and manual updates available. Changes to the release repository, verification key and maintenance window require local administrator access to the protected update configuration.

The publishing computer holds the signing key. Use a new protected directory outside the source tree for the first key only. Replace `owner/repository` with the public GitHub repository. The release executable can generate the key or sign a locally built archive.

```sh
dotnet src/FamilyPC/bin/Release/net10.0/FamilyPC.dll release-key "$publisher" owner/repository
dotnet src/FamilyPC/bin/Release/net10.0/FamilyPC.dll sign "$publisher" "$archive"
```

Transfer only `updates.json` into the private enrollment folder before installation. Verify the public key independently. Keep `signing.pem` offline when unused and maintain a secure backup. For an existing installation an administrator can put the verified settings under the protected ProgramData store. Removing that settings file suspends new feed checks. Recovery of a previously interrupted switch is independent.

For each new release, increment the three-part version, rebuild the archive and sign it using the matching build. The signing command verifies the metadata and inspects the extracted package. A published stable release tagged `vX.Y.Z` must contain `FamilyPC-win-x64.zip`, `family-pc-release.json` and `family-pc-release.sig`. Keep the SHA-256 file alongside the archive for manual transfer. A commit to the main branch alone does not distribute an update. The release signature covers the package metadata and digest. It is separate from Windows Authenticode and iPhone code signing.

The supervisor checks the latest stable metadata every four hours with no GitHub account on the PC. The default window is **2–5 am in the configured PC time zone** after **ten uninterrupted quiet minutes**. Set `startHour`, `endHour` and `quietMinutes` in the trusted settings to change it. The hour range includes its start and excludes its end. An overnight range may cross midnight. Equal hours are invalid.

An unlocked session, an unverified session state, active SSH sessions detected by the local process checks, recent phone activity or a stale worker report defer activation. A long observation gap resets the quiet timer. Before switching, the supervisor verifies the signed offer again, checks the archive and repeats activity checks. It restarts Family PC services without rebooting Windows. An exclusive lock serializes activation, rollback and enforcement changes. A protected journal allows the recovery supervisor to restore the previous version after interruption. The new worker refreshes that supervisor after startup.

Inspect **Devices → PC health** or the native **PC health** tab after an update. A failed or rolled-back version is held to avoid retry loops. Publish a newer signed version to resume automatic upgrades. If recovery continues to fail, preserve the journal and database, check available disk space, Windows Event Viewer and the service paths before intervening.

Back up ProgramData\\FamilyPC locally with the services stopped, using an administrator-only encrypted backup location. It contains private key material, phone records and activity. Keep it out of Git. To rotate a local certificate, stop FamilyPC, move both certificate files into that backup, run the installed executable with `certificate` and the absolute store directory, restart the dashboard and verify the replacement fingerprint before changing phone trust. Restore the previous files if validation fails.

## Boundaries

This is a household tool for standard Windows accounts. It does not replace an operating system security boundary. It measures the physical console and the foreground process, without RDP accounting or page-level browser history. The two-second companion poll and five-second session sample are approximate. The worker stores hourly app totals and a current summary transactionally in SQLite, typically every 15 seconds. The phone reports stale data after 35 seconds. History stays on the PC indefinitely. A lost or disabled companion leaves app-level limits unavailable.

Web controls write per-user policies for managed Chrome and Edge. Specific exceptions can override broader rules. [Microsoft’s Edge policy reference](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-browser-policies/urlblocklist) documents limitations including Microsoft-signed-in profiles. Allowlisting a site includes subdomains over HTTPS. Already-loaded pages, background processes, other apps and other browsers need separate consideration.

## Native controls and requests

The Start menu entry **Family PC Admin** opens the native Windows dashboard after an administrator elevation prompt. Its local controls work without the phone. It reads the same protected settings as the dashboard and uses an exclusive write lock plus a revision check to avoid overwriting a phone edit. A machine-wide installed-program list and a link to Windows settings let an administrator review and remove software. The inventory does not detect every portable or per-user program.

For enrolled children, **My time** shows time left, scheduled hours, websites, app limits, removable-storage rules and requests. Closing the window leaves the visible tray icon available. The companion communicates with the worker over a local pipe restricted to that child's SID. It cannot select a different child's profile. A child can ask for extra time, a website, removal of a foreground app limit, 15 minutes of removable storage, or help installing a program.

The parent can approve or decline on Windows or on the phone. The dashboard polls while open. A reminder updates the request after 15 minutes. It does not send a text or cloud notification. A child can have eight distinct pending requests. Installation approval means a parent agreed to take care of it. An adult still selects, verifies and runs the actual installer. Approving an app limit does not override a separate AppLocker denial.

## Windows application control

The standard installer does not modify AppLocker. Use the separate policy tool only on a supported standalone PC. Review the effective policy, preserve recovery access, inspect user-writable locations and test normal school software. This step is independent of the time-limit preview switch.

```powershell
.\Application-Control.ps1 -Computer $computer -Action Plan
```

Plan writes a proposed local policy, its checksum and the current local and effective policy under the protected store. The optional BlockedPrograms array names additional executables in Program Files to deny for the enrolled children. The generator keeps existing rules. For an empty collection it preserves the previous unrestricted default for other accounts and adds explicit denials for children. The proposed rules cover Windows Installer packages, scripts, the Microsoft Store, Desktop App Installer and executables outside Windows and Program Files, with extra denials for temporary folders. Check user-writable subdirectories, packaged apps, embedded browsers, interpreters and any software that can install its own extensions. This baseline cannot guarantee that every kind of installation is covered.

For a clean PC, review the XML and supply the printed digest as ReviewedSHA256 to the Audit action first. Review the resulting AppLocker logs. Generate and review a fresh Plan before selecting Enforce. The generator refuses to downgrade existing controls to audit or to enable unrelated audit rules. Existing rules that prevent audit require separate review in a test environment. Validate both chosen child accounts and the unrestricted recovery administrator. Keep the original policy backup. The Restore action refuses to overwrite independent changes. It leaves the Application Identity service running.

[Microsoft AppLocker rule behavior](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/applocker/understanding-applocker-rule-behavior) explains why explicit denials take precedence. Verify actual launches after policy refresh and reboot.

## Storage, sleep and administrative access

Enforcement applies the Windows per-user **All Removable Storage classes** policy to enrolled accounts by default. It covers more than USB flash drives, including other removable storage classes. Keyboards and mice are outside its scope. The worker leaves a pre-existing setting under another administrator's control. Check for policy conflicts, already-open files and devices that Windows classifies as fixed disks. Test read and write after sign-in, unplug and reconnect, and test the end of a temporary grant. A timer changing the registry cannot guarantee immediate disconnection of an already-open volume. See [Microsoft removable storage policy](https://learn.microsoft.com/en-us/windows/client-management/mdm/policy-csp-admx-removablestorage).

The separate Set-DesktopPower.ps1 tool takes a Computer parameter. Its WhatIf switch previews disabling automatic sleep and hibernation on AC for the active power plan. It saves the original timeouts for its Restore switch. It leaves the screen, lock timer and battery settings alone. A manual shutdown or power loss can still interrupt administration.

The health panel reads local SSH service and listener status, Tailscale service status, AC timeouts, AppLocker collection flags, disk space and worker reports. These signals do not establish remote connectivity or verify a specific user's effective policy. Independently verify key-based login and the tailnet rules from the designated admin workstation after a cold boot. Never expose the dashboard or port 22 through an internet-facing router.

For optional ownership and startup checks, place `checks.json` alongside `device.json` in the private configuration. Use the actual SID of an enabled local administrator outside the child roster. Both local scheduled-task paths are optional. The example names are placeholders.

```json
{
  "adminSid": "S-1-5-21-1-2-3-1000",
  "codexTask": "\\Family\\Codex",
  "adminTask": "\\Family\\Administrator"
}
```

The worker checks the owner of running Codex processes, configured task identity, boot triggers and last task results. It reports automatic desktop logon separately. The PC health command prints a local JSON snapshot.

```powershell
$root = "$env:ProgramData\FamilyPC"
$release = (Get-Content "$root\current.txt" -Raw).Trim()
& "$release\FamilyPC.exe" health $root
```

These checks never launch Codex, sign in an administrator, change sleep settings, enroll Tailscale, start SSH or modify the external tasks. Set up any of those independently. A matching process owner alone cannot confirm that remote administration works.
