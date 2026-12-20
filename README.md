# Family PC

A Windows family computer with controls on a parent's iPhone. The PC hosts its own HTTPS dashboard, stores activity locally in SQLite and continues applying rules without a phone connected.

<p>
  <img src="docs/preview/today.png" width="30%" alt="Active time and controls for a fictional profile">
  <img src="docs/preview/request.png" width="30%" alt="A child asks for a website and a parent decides">
  <img src="docs/preview/history.png" width="30%" alt="Activity by hour and application">
</p>

Preview the native Windows [administrator dashboard](docs/preview/parent.png) and [child dashboard](docs/preview/child.png). Each screenshot shows a separate fictional test session.

**Early preview.** Start with fictional profiles, then verify the Windows installation in preview mode. Keep existing safeguards in place until you have checked effective policies in each child's account.

- See who is using the physical console, their active app and time remaining.
- Explore seven-day totals and permanent hourly app history. Locked time and periods after three idle minutes are excluded.
- Set weekday and weekend windows, daily budgets and same-day bonus time. Pause and resume without closing work.
- Choose approved-only browsing or a block list for managed Edge and Chrome. Add daily limits for foreground apps.
- Use native Windows parent and child dashboards to ask, remind, approve and decline.
- Stage AppLocker installer restrictions, manage removable drives and check Windows service health.
- Pair and revoke phones on the home LAN. Administrative SSH access is separate from the parent dashboard.

The visible Windows companion reports executable names. App restrictions minimize windows and depend on the companion running. Browser rules do not cover every internet client. This project does not capture screenshots, window titles, typed input or browsing history.

The Home Screen web app works without Apple signing. An [optional native SwiftUI project](ios/) is available for a signed iPhone build.

## Try a local demo

Use .NET 10 and run the following from the checkout.

```sh
dotnet run --project src/FamilyPC -- demo
```

Open [the demo](http://127.0.0.1:5077). It binds to loopback, has fictional profiles and discards changes on clean exit. Production uses HTTPS and one-time pairing.

## Verification

```sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run --project tests/Checks -c Release --no-build
```

With the demo running, the optional interaction test uses an isolated Playwright CLI session.

```sh
playwright-cli -s=family-pc open http://127.0.0.1:5077 --browser=chromium
playwright-cli -s=family-pc run-code --filename=tests/browser.js
playwright-cli -s=family-pc close
```

Keep household names, Windows identities, deployment settings, pairing data and live history outside this checkout.

## Windows deployment

Follow [the installation and recovery guide](docs/windows.md) to create the local configuration, verify home-network TLS, pair the iPhone, test enforcement and update or roll back. Windows verification is a manually dispatched check using synthetic accounts. Household installations never require GitHub login on the PC.
