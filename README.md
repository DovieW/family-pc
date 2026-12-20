# Family PC

Manage a shared Windows PC from a parent's iPhone on home Wi-Fi or from the native Windows administrator dashboard. The PC hosts the HTTPS app, keeps activity history in SQLite and applies rules even when the phone is offline.

<p>
  <img src="docs/preview/today.png" width="30%" alt="Active time and controls for a fictional child">
  <img src="docs/preview/request.png" width="30%" alt="A child asks for a website and a parent decides">
  <img src="docs/preview/live.png" width="30%" alt="A fictional shared desktop in Live View">
</p>

See the [administrator dashboard](docs/preview/parent.png), [child dashboard](docs/preview/child.png) and [permanent activity history](docs/preview/history.png). These previews use separate fictional sessions.

**Preview build.** Start with separate standard accounts and keep an unrestricted recovery administrator. Check actual Windows enforcement on the target PC before retiring another filter.

## What the family can do

- **Parents** can see who's active, time remaining, the foreground app and a family request inbox. Review any day by hour and app. Activity history stays on the PC indefinitely.
- **Time and access** include weekday and weekend hours, daily budgets, same-day bonuses, pause and resume, and per-app limits. Use an approved list or a block list for managed Edge and Chrome.
- **Chrome Incognito** is disabled for enrolled child accounts during enforcement. Verify the effective policy on Windows. Guest mode and other browsers have separate controls.
- **[Chrome extension](docs/chrome.md)** lets a child ask for a site or more time, see replies and remind a parent. The popup suggests a domain locally when opened. Only a submitted domain goes into the request inbox. Site blocking works independently.
- **Children** can see their own allowance, rules and requests. They can ask for time, sites, apps, temporary storage access or help installing a program. A reminder moves a pending request back up the list.
- **Windows administrators** can review installed programs, stage installer and launch restrictions, manage removable storage and check Windows services, update status, power, SSH, Tailscale and Codex startup.
- **Live View** shows an enrolled child's selected display with a visible status and Stop control. By default, the child chooses **Share for this sign-in** on the PC. Parents can reconnect without another prompt until the child stops, locks or switches accounts. Each profile can instead require a [prompt on every visit](docs/preview/prompt.png) or disable sharing.
- **Updates** can use a signed release feed, a quiet overnight window and automatic restart and recovery. The Windows services start before desktop sign-in. External administration tools are configured separately.

The visible companion reports foreground executable names. App limits minimize windows and require the companion. Windows application control is a separate, reviewed step for restricting launches and installers. Browser policies apply only to supported profiles and clients. Family PC does not record Live View, audio, typed input, window titles or URLs.

## Try it on the development computer

Use .NET 10 and run the following from the checkout.

```sh
dotnet run --project src/FamilyPC -- demo
```

Open [the local demo](http://127.0.0.1:5077). It binds to loopback, draws a fictional desktop and discards demo changes on clean exit. Production uses HTTPS and one-time pairing on the home LAN.

## Set up Windows and the iPhone

Follow the [installation and recovery guide](docs/windows.md) for preview mode, certificate trust, phone pairing, enforcement checks, safe updates and rollback. On an iPhone, use [Add to Home Screen](https://support.apple.com/guide/iphone/open-as-web-app-iphea86e5236/ios) and enable **Open as Web App**. The web app needs no developer membership. An [optional native SwiftUI client](ios/) is available for a signed build.

The installed web app can open an offline connection screen. Controls and activity need a connection to the PC. Its offline cache contains only public interface assets.

## Verification

```sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run --project tests/Checks -c Release --no-build
dotnet run --project tests/Mutations -c Release --no-build
node --test tests/chrome/domain.test.mjs
python3 ops/Build-Chrome.py
```

Read the [mutation test record](docs/mutation-testing.md) for reproducible bugs, the counting rule and coverage limits. The [Windows preview check](https://github.com/DovieW/family-pc/actions/runs/50677647388) builds the software and runs the rule tests, synthetic UI and frame rendering, policy generation and simulated recovery. The [iPhone check](https://github.com/DovieW/family-pc/actions/runs/50675247554) compiles the unsigned SwiftUI client. These manual checks leave service installation, real display sharing, physical storage devices and enforcement on target hardware for separate verification.

With the loopback demo running, use an isolated Playwright CLI session.

```sh
playwright-cli -s=family-pc open http://127.0.0.1:5077 --browser=chromium
for suite in browser pwa viewer health
do
    playwright-cli -s=family-pc run-code --filename="tests/$suite.js"
done
playwright-cli -s=family-pc close
```

Keep household names, Windows identities, deployment settings, release signing keys, pairing data and live history outside this checkout.
