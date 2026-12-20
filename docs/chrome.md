# Family PC in Chrome

Family PC uses browser policy for website rules. The optional **Ask a parent** popup lets a child ask for a website or 15 more minutes, review replies and send a reminder. Both the Windows dashboard and the iPhone see the same inbox.

## How a website rule takes effect

1. A parent saves a change in the dashboard. The child’s rule lives in the protected local policy file. Approving a website adds its domain to the allowed list and removes a matching block. The approval lasts until a parent changes it.
2. Every five seconds the worker reads the last valid rules. During enforcement it writes numbered strings under `HKEY_USERS\<enrolled SID>\Software\Policies\Google\Chrome` and `...\Microsoft\Edge`. A signed-out user with an unloaded registry hive stays pending. Preview mode leaves existing website policies in place.
3. Chrome and Edge apply their effective rules on browser policy refresh. The Windows poll interval is separate from the browser refresh interval. Some profiles or other management policies can override or ignore the values.

| Family setting | URLBlocklist | URLAllowlist |
| --- | --- | --- |
| Only approved websites | `*` plus explicit blocked domains | One `https://domain` per approval |
| All except blocked websites | Only explicit blocked domains | HTTPS exceptions for approved domains |

For example, approving `school.example` includes `https://math.school.example`. A more specific `games.school.example` block can exclude that branch. A plain domain block covers subdomains. The popup shows saved rule hints. Chrome’s actual decision also depends on the URL, scheme, more specific matches and effective policy. See [Chrome’s URL format and matching rules](https://support.google.com/chrome/a/answer/9942583?hl=en) and [Edge URLBlocklist](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-policies/urlblocklist).

Chrome Incognito uses the separate `IncognitoModeAvailability` policy set to `1` for enrolled children in enforcement mode. Website filtering and Incognito restrictions work without the popup or a DNS service. They do not cover every application, every profile or every in-page change. A page already loaded may remain visible. Test Guest mode, other browsers, embedded content and direct links. Use the [Windows guide](windows.md) to verify application restrictions separately.

## Turn controls off independently

In [Child controls](settings.md), **Filter websites**, **Block Chrome Incognito** and **Chrome popup** have independent switches. During enforcement the worker removes the URL entries it owns when filtering is turned off. It compares current entries with its last saved lists and leaves edited or added values for review. Older policies with only an ownership marker treat numbered values in those lists as managed. A disabled Incognito restriction removes only a marked DWORD still set to 1. Preview leaves browser values untouched. Check the effective policies after changing either setting.

Turning off the popup leaves its registration in place. Version 1.1 displays an off message and skips the active tab lookup. Turning off **Allow requests** also turns off the popup. With only one kind of request enabled, the popup offers that action. A parent can separately turn off reminders. The worker checks these settings before writing any request.

## Choose how to distribute the popup

On a standalone Windows PC the supported everyday route is a Chrome Web Store build, which can be listed as unlisted. Anyone with an unlisted link may find the listing. A self-hosted CRX requires a supported managed environment on Windows. The Linux self-hosting option does not carry over automatically. See [Chrome distribution](https://developer.chrome.com/docs/extensions/how-to/distribute) and [Windows extension policies](https://support.google.com/chrome/a/answer/7532015?hl=en).

The upload package and Windows release are separate. From the source checkout, use Python 3.9+ and a current Node.js release.

```sh
node --test tests/chrome/domain.test.mjs
python3 ops/Build-Chrome.py
```

The build prints the versioned ZIP and SHA-256 digest under `artifacts/extension`. It includes ten extension files at the archive root. It does not create a store listing or a signed CRX. Use the ID assigned to the verified Family PC item in the [Chrome Web Store dashboard](https://developer.chrome.com/docs/webstore/publish/). Chrome handles store updates. The Windows updater handles the native host.

For a development test without store publication, use Chrome’s [Load unpacked](https://developer.chrome.com/docs/extensions/get-started/tutorial/hello-world#load-unpacked) on a test profile with the reviewed `extension` directory. Use the ID Chrome shows in `chrome://extensions` and register in Manual mode. An unpacked build can be changed, disabled or removed, and its ID can change when moved. Avoid developer mode for everyday child accounts. The native Windows child dashboard works on its own.

## Connect one child

Use the scripts from a matching Windows package, version 0.4.0 or later for the feature switches. Sign the enrolled standard user into Windows, then switch to the separate administrator while leaving the child signed in. In elevated 64-bit Windows PowerShell, supply the expected PC name, the exact enrolled ID and the verified extension ID. Run the first command to preview the target. Run the second only when ready to register.

```powershell
$computer = Read-Host 'Expected Windows computer name'
$child = Read-Host 'Enrolled child ID'
$extension = Read-Host 'Verified Family PC Chrome extension ID'
.\Set-ChromeExtension.ps1 -Computer $computer -ChildId $child -ExtensionId $extension -Mode Manual -WhatIf
.\Set-ChromeExtension.ps1 -Computer $computer -ChildId $child -ExtensionId $extension -Mode Manual
```

| Mode | What the administrator requests |
| --- | --- |
| Manual (default) | Register the local native messaging host. Add the verified extension separately. |
| Recommended | Request `normal_installed` from the Chrome Web Store. The user can disable it. |
| Required | Request `force_installed` from the Chrome Web Store. This requires Chrome to accept management for the profile. |

Use Recommended or Required only with the published store ID. Setup leaves toolbar pinning at Chrome’s default. The popup is available in the Extensions menu and identifiable in `chrome://extensions`. Registration is per Windows user and may apply to multiple Chrome profiles under that user. The administrator and other users need no extension.

The command refuses to replace unrelated `ExtensionSettings` or native host registrations. Changing the trusted extension ID requires removal first. It matches the active release and roster under the same lock used for updates. The host manifest under `Program Files\FamilyPC\chrome` names a single [native messaging](https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging) origin. Updates and rollbacks refresh its executable path. A rollback to a Windows version before 0.3.0 leaves the popup unavailable.

## Verify and remove

1. Under the child account open `chrome://policy`, reload policies and check the scope, values and status of URL lists, Incognito and any requested `ExtensionSettings`. Test navigation in the intended profile and repeat the website checks in `edge://policy`. Verify the administrator separately.
2. Check **PC health**. Host registration confirms the Windows connection is configured. Open **Extensions → Family PC** to verify the extension and check the name and time. If policy installation is unavailable, use Manual with the verified store listing.
3. Ask for a test domain, confirm the parent inbox shows the right child and respond. Refresh the popup, then check navigation after policy refresh. Try a reminder after 15 minutes. If Chrome withholds the tab URL on an error page, enter a domain manually.
4. To disconnect, run the following command with the same child signed in. Remove any manually installed extension through Chrome. Review the effective policies again. Removal preserves unrelated settings, family rules and the permanent local history.

```powershell
.\Set-ChromeExtension.ps1 -Computer $computer -ChildId $child -Remove
```

## Privacy and permissions

**activeTab** allows a local domain suggestion only when someone opens the popup. The full tab URL stays inside the popup. Only the submitted domain is included in a website request. No path, query, fragment, page text or background browsing history is sent. Restricted tabs support manual entry.

**nativeMessaging** lets Chrome start a short-lived Windows process as the current user. It sends status, website, time or reminder requests over that child’s local pipe. The popup cannot select an account, approve changes, start screen sharing or replace the desktop activity signal. It has no background script, page injection, remote requests or persistent browser storage.

Family PC keeps submitted requests, decisions and reminders on the Windows PC indefinitely. Authorized parents can see them in the local dashboard. The Windows companion separately measures time and foreground app names. If the extension cannot confirm delivery, check the inbox before retrying.

## Test the popup without installing it

Serve only the extension directory from the repository root with `python3 -m http.server 5084 --bind 127.0.0.1 --directory extension`. In a second terminal, run the UI fixture. It supplies fictional browser and Windows responses, checks the messages and saves screenshots under `artifacts/extension`. Stop the temporary server afterward.

```sh
playwright-cli -s=family-popup open http://127.0.0.1:5084/popup.html --browser=chromium
playwright-cli -s=family-popup run-code --filename=tests/chrome/popup.js
playwright-cli -s=family-popup close
```

To exercise the packaged popup and parent web app together, build the extension ZIP, then start the optional integration fixture in a new terminal. It uses an isolated loopback port, native message framing, a fresh named pipe, the application request handler and temporary SQLite history. Chromium's extension API and the Windows process launcher are simulated. No real account or Chrome installation is involved. Start each run with a fresh fixture.

```sh
dotnet run --project tests/Checks -c Release -- chrome-fixture artifacts/extension/family-pc-chrome-1.1.0.zip
```

From a second terminal, run the following. Stop the fixture with Ctrl+C when finished.

```sh
playwright-cli -s=family-bridge open http://127.0.0.1:5085/ --browser=chromium
playwright-cli -s=family-bridge run-code --filename=tests/chrome/roundtrip.js
playwright-cli -s=family-bridge close
```
