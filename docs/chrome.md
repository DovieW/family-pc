# Family PC in Chrome

Windows writes website rules for enrolled children. The Chrome extension adds **Requests and activity**. A child can see their time, ask for a site or more time and read a parent’s reply. Parents can independently enable active-site reporting, URL and title history, playback detection and reminders. Website rules continue to work without the popup or any DNS subscription.

## Profiles and activity budgets

The popup can show the current profile, request a temporary change, request more time for a limited category and include a short explanation. Turn these on in [Family tools](family.md). Together requests stay in the Windows child dashboard. The extension can only request changes for its own Windows account.

The worker combines active profile settings, time-limited permissions, website timers and category cutoffs before writing browser policy. For Chrome with activity and website reporting enabled, the reporter also receives a short-lived set of affected domains. An approved-only profile can stop an already open page when its rules take effect. A depleted category needs activity time. A temporary website allowance alone cannot reset that balance. Separate website and program limits still apply. The extension does not enforce the rules in Edge, unmanaged browsers or other apps.

## Where a website rule takes effect

1. A parent saves a rule in either dashboard. A website request normally gives **30 minutes**. Parents can set another duration, choose the rest of today, approve permanently, or revoke the timer early. The saved rule returns when a temporary approval ends.
2. On a five-second cycle the worker derives today’s rules, site budgets and temporary exceptions. With enforcement on, it writes `URLBlocklist` and `URLAllowlist` under `HKEY_USERS\<enrolled SID>\Software\Policies\Google\Chrome` and `...\Microsoft\Edge`. An unloaded Windows profile stays pending. Preview leaves browser values alone.
3. Chrome and Edge reload policy on their own schedules. Check the effective values in `chrome://policy` and `edge://policy` and try real navigations. The dashboard distinguishes the Windows write from independent browser confirmation.

| Family setting | URLBlocklist | URLAllowlist |
| --- | --- | --- |
| Only approved websites | `*` plus blocked domains | One `https://domain` per approval |
| All except blocked websites | Blocked domains | HTTPS exceptions for approved domains |

For example, an approval for `school.example` includes `https://math.school.example`. A more specific `games.school.example` block can exclude that branch. Scheme, subdomain and policy priority matter. See [Chrome URL matching](https://support.google.com/chrome/a/answer/9942583?hl=en) and [Edge URLBlocklist](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies/urlblocklist).

Daily website limits aggregate active seconds on the domain and its subdomains. When a budget runs out, the worker blocks the domain and removes its ordinary approvals for the day. A timed parent exception can reopen it. Measuring these seconds needs the reporting extension, activity and website history. The same effective lists go to Edge, but Chrome supplies the meter. With enforcement on, the PC also sends a short-lived list of exhausted domains and applicable exceptions to the matching Windows user's extension. Each Chrome profile checks open HTTP(S) tabs, including background tabs, roughly every five seconds. A matching tab switches to a local **Time for a break** page. Family PC rechecks the tab before acting, skips pending navigations and keeps the original page in Chrome’s Back history. The replacement URL contains only the domain. A child can ask a parent, check a reply, remind after the cooldown and return with a button. Turning off requests hides those actions.

If Chrome refuses a navigation, the extension reports a failure to the parent dashboards. A sustained failure also requests the configured Chrome network pause. A stale or previous-day response cannot redirect a tab. This is sampled enforcement. Sleeping devices, modal dialogs, embedded frames and delayed browser activity can delay or prevent a transition. This open-tab check covers Chrome, leaving Edge and embedded apps outside the meter. Restrict network access to reviewed programs if policy must cover other browsers.

**Chrome Incognito** uses `IncognitoModeAvailability=1` by default during enforcement. The separate **Block Chrome Guest** switch requests `BrowserGuestModeEnabled=0`. A corresponding Windows write can still be reported when URL filtering is off. Verify actual behavior including exceptions and existing profiles. See [Incognito policy](https://chromeenterprise.google/policies/incognito-mode-availability/) and [Guest policy](https://chromeenterprise.google/intl/en_uk/policies/browser-guest-mode-enabled/).

Turning off website filtering during enforcement releases matching entries owned by Family PC. Later administrator edits on a managed list are preserved for review. Legacy policies with just a list marker treat numbered entries as owned. Turning off a privacy switch removes only the matching managed DWORD. Back up unfamiliar local policy before starting. Use [Child controls](settings.md) to change these switches separately.

## What the extension records

Version 2.2.0 uses a Manifest V3 service worker. The popup, the Windows child dashboard and the sign-in notice describe activity collection. The extension remains visible under Extensions. Its action shows `ON` for website history and `!` for a failed connection. Family PC leaves toolbar pinning to Chrome.

| Choice | What reaches Windows |
| --- | --- |
| Activity or website history off | No URL or title. A version heartbeat and a playback signal if enabled. Submitted requests remain in the inbox. |
| Website history on | Active domain and time, plus observed top-level policy blocks. |
| URLs and page titles on | Ordinary HTTP(S) addresses including paths, queries, fragments and page titles. Sensitive fields are filtered on the PC and in the extension. |
| Activity plus playback | An audible, unmuted foreground tab can keep time running without input. No audio samples are transmitted. |

Chrome supplies active tab, focus, navigation and audible state through `tabs` and `webNavigation`. While monitoring is active, the open [native messaging connection](https://developer.chrome.com/docs/extensions/develop/concepts/service-workers/lifecycle) carries a heartbeat about every five seconds. The `alarms` fallback requests a check every 30 seconds. Each running extension worker generates a random, in-memory identifier. A background profile cannot clear or refresh another profile’s foreground reading. Switching to another window transfers focus immediately. The identifier never enters the history database. `nativeMessaging` carries reports and replies through a signed-in user’s local Windows process and named pipe. The enrollment identity comes from Windows. The worker also checks for an unlocked console and a recent foreground Chrome report before recording a visit. A popup cannot approve changes or enable screen sharing.

Only submitted domains enter site **requests**. The independent **activity history** uses ordinary page URLs and titles when enabled. The two filters drop user information, known credential parameters and suspicious opaque fields. Private paths fall back to the domain. Filters cannot recognize all private information in a page address or title. Use domain-only mode if detailed history is inappropriate. No form reading, keystrokes, page content scripts, browsing-history import or external tracking service. History, decisions and reminders stay in SQLite on this PC indefinitely. The reporting signal is best effort. Fast navigations can coalesce.

Turning off `chromeRequests` or `requests` disables requests in the popup. The other reporting settings still apply. A current extension report is valid for 75 seconds. With `requireChrome`, `internetControl` and `websites` on, an open Chrome window without current reports for two minutes triggers a request to suspend Chrome’s network access in Enforce mode. This depends on authorized local Windows network rules. Check **Protection status** for both the browser and the network result. A closed browser and a locked or switched session do not trigger this action. A parent can grant a recovery exception of up to an hour while repairing the connection.

## Prepare managed distribution

Family PC has its own extension ID, signing key and update location. Keep them separate from any other extension. Windows Pro by itself does not establish management. Google permits forced off-store installation on Windows joined to Active Directory or Microsoft Entra ID, or enrolled in Chrome Enterprise Core. Review the [Chromium installation policy](https://raw.githubusercontent.com/chromium/chromium/main/components/policy/resources/templates/policy_definitions/Extensions/ExtensionInstallForcelist.yaml) and [Windows extension settings](https://support.google.com/chrome/a/answer/7532015?hl=en). Verify the effective scope on a real child profile and confirm adult profiles are unaffected before relying on Required mode.

From the checkout, run a local preview with a fictional ID. No publication, key generation or browser enrollment occurs.

```sh
node --test tests/chrome/*.test.mjs
python3 ops/Build-Chrome.py
python3 ops/Stage-Chrome.py --origin https://extensions.example.org --id aaaaaaaaaaaaaaaabbbbbbbbbbbbbbbb
```

The builder checks the manifest, assets and script syntax and prints the ZIP location and SHA-256. The staging preview prints update XML. To stage a real package separately, use a reviewed HTTPS origin, the corresponding 32-letter ID, `--key` pointing to a dedicated private RSA PEM outside Git and `--previous first` or the last published version. This needs local Chrome and OpenSSL. The staging command verifies the key identity, version increase, CRX3 structure and packaged manifest. It writes a Cloudflare static-assets project to `artifacts/extension/cloudflare-<version>`. Publish only the reviewed public assets in a separate deployment. Keep signing material and review records private. Confirm that the public XML and versioned CRX agree before connecting any PC. Chrome handles extension updates. The Windows updater refreshes the native host.

For a store distribution, upload the ZIP to the [Chrome Web Store dashboard](https://developer.chrome.com/docs/webstore/publish/) and use the issued ID. For a development-only profile, follow [Load unpacked](https://developer.chrome.com/docs/extensions/get-started/tutorial/hello-world#load-unpacked) and register the displayed ID in Manual mode. An unpacked extension can be changed or removed. The child dashboard remains usable without Chrome.

## Connect a child after local approval

Use the 2.2.0 extension with Family PC 0.7.0. Stage the extension first when upgrading. Its capability probe preserves the previous host's message format. Family PC 0.7.0 requires a current, profile-aware reporter for category and profile cutoffs before it can verify Chrome protection. Keep the enrolled child signed in, switch to the separate administrator, then use elevated 64-bit Windows PowerShell. Review the target and the extension ID. This example only previews the intended change.

```powershell
$computer = Read-Host 'Expected Windows computer name'
$child = Read-Host 'Enrolled child ID'
$extension = Read-Host 'Verified Family PC extension ID'
.\Set-ChromeExtension.ps1 -Computer $computer -ChildId $child -ExtensionId $extension `
    -Mode Required -EnterpriseManaged -UpdateUrl https://extensions.example.org/family-pc/updates.xml -WhatIf
```

Use the actual URL. Omit `-WhatIf` only for an authorized registration. `-EnterpriseManaged` is an operator declaration, with no enrollment action. A successful script returns `browserVerified=false` until you check Chrome separately.

| Mode | Windows action |
| --- | --- |
| Manual | Register only the local native messaging host. Add the verified extension separately. |
| Recommended | Request `normal_installed` from the Chrome Web Store. The user can disable it. |
| Required | Request `force_installed` from the store, or supply both managed-feed options for a self-hosted build. |

Registration targets one Windows user. It can affect multiple Chrome profiles under that account. The tool preserves unrelated `ExtensionSettings` and existing host registrations. A change of ID requires removal first. The manifest under `Program Files\FamilyPC\chrome` names a single [native messaging](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging) origin. Updating and rolling back the Windows release refreshes its executable path.

## Verify and remove

1. In the child profile inspect `chrome://management`, `chrome://extensions` and `chrome://policy`. Reload and check the status and scope of each relevant policy. Confirm version 2.2.0 or later and verify **Protection status** while the child is signed in. Registration by itself proves only configuration.
2. Ask for a test domain. Verify the named child, timed approval, parent reply, reminder after 15 minutes, expiry and revocation. Use a harmless example page to test the two history levels and off. Recheck the independent administrator.
3. If reporting cannot be confirmed, keep the existing filter in place. Use the [pilot checks](pilot.md) for browser recovery, network and rollback testing.
4. To disconnect, disable mandatory reporting for that child first. Run `.\Set-ChromeExtension.ps1 -Computer $computer -ChildId $child -Remove` with the same child signed in. Remove a manual extension through Chrome. Recheck the effective policies. Removing an extension leaves saved family rules and history intact.

## Test the popup without installing it

Serve only the extension directory from the repository root with `python3 -m http.server 5084 --bind 127.0.0.1 --directory extension`. In a second terminal, run the UI fixture. It supplies fictional browser and Windows responses, checks the messages and saves screenshots under `artifacts/extension`. Stop the temporary server afterward.

```sh
playwright-cli -s=family-popup open http://127.0.0.1:5084/popup.html --browser=chromium
playwright-cli -s=family-popup run-code --filename=tests/chrome/popup.js
playwright-cli -s=family-popup close
```

To exercise the packaged popup and parent web app together, build the extension ZIP, then start the optional integration fixture in a new terminal. It uses an isolated loopback port, native message framing, a fresh named pipe, the application request handler and temporary SQLite history. Chromium's extension API and the Windows process launcher are simulated. No real account or Chrome installation is involved. Start each run with a fresh fixture.

```sh
dotnet run --project tests/Checks -c Release -- chrome-fixture artifacts/extension/family-pc-chrome-2.2.0.zip
```

The test reads the version from the packaged manifest. It checks a domain limit and a separate profile category cutoff. In the second case the profile allows a site and a parent adds a temporary site grant, but the Videos budget is zero. The simulated tab must still stop. The child requests more Videos time from that screen. After approval in the parent app, the child can return to the site with the Games and regular balances unchanged.

From a second terminal, run the following. Stop the fixture with Ctrl+C when finished.

```sh
playwright-cli -s=family-bridge open http://127.0.0.1:5085/ --browser=chromium
playwright-cli -s=family-bridge run-code --filename=tests/chrome/roundtrip.js
playwright-cli -s=family-bridge close
```
