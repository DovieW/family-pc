# Reproduce Family PC checks and previews

Run from the checkout after the [release build and baseline checks](../README.md#set-up-and-verify). Keep all tests on fictional accounts, loopback or disposable fixtures. The desktop workflow uses a temporary registry subtree, local SQLite databases and synthetic windows. Service installation and real device policy are outside that workflow.

## Time, recovery and memory

```sh
dotnet run --project tests/Checks -c Release --no-build -- --shared-clocks
dotnet run --project tests/Checks -c Release --no-build -- --profile-clocks
dotnet run --project tests/Checks -c Release --no-build -- --endurance 24
dotnet run --project tests/Checks -c Release --no-build -- --endurance 744
python3 -B tests/Mutations/audit.py
```

The [shared countdown check](Checks/SharedClocks.cs) compares a slow second-by-second reference with the production countdown and metering logic for 4,096 seeded sessions with 2–12 participants. It varies the daily limits, prior use, cap reservations, availability of extra time and choice of payment. It runs alongside the ordinary checks and can also run by itself. The mutation runner uses the shorter boundary tests.

The [profile calendar check](Checks/ProfileClocks.cs) places weekly, vacation and temporary assignments in 2,048 fictional calendars. It steps through each calendar in elapsed quarter hours and compares the current and next profile to the app's calculation. [Separate examples](Checks/FamilyTimingChecks.cs) check an exact timer, two vacation windows ending on different dates, a long vacation that runs into a weekly schedule and Sunday windows that repeat or disappear when clocks change.

The two endurance commands simulate a day and 31 days respectively. They advance a test clock in five-second steps, persist real SQLite samples and read reports. Afterward they compare every day and every page of the timeline with the test clock, including the active profile, site, category, exempt seconds and shared cap charges. The simulator keeps sampling after a rule would stop access so it can check all 24 hours. No Windows session is locked. Results include simulated hours, measured wall time, CPU, handles and memory. For the historical mutation audit use a trusted checkout with complete Git history and restored packages. See the [counting rules](../docs/mutation-testing.md).

On Windows use `dotnet run --project tests/DesktopChecks -c Release --no-build`. It exercises the native dashboards, renders synthetic frames and saves PNGs under `screens/`. A manual desktop workflow run can add 15 or 60 minutes of real-time resource sampling in a disposable Windows runner with synthetic screens and a temporary database. The default run skips this extra step. The optional `-- --soak-minutes 1440` runs the desktop exercise for a real day on an available test machine. This is distinct from an accelerated simulation. For a separate Linux latency check, use `python3 -B tests/measure.py <demo-process-id>` against a dedicated local demo or showcase. It reads 6,000 synthetic dashboard responses and reports median and p95 latency, resident memory and descriptor counts.

The Windows workflow also runs `tests/AppLocker.Tests.ps1` in Windows PowerShell. The [offline evaluator](https://learn.microsoft.com/en-us/powershell/module/applocker/test-applockerpolicy?view=windowsserver2025-ps) reads three generated XML policies against the same local account to test enrollment, a reviewed program block and an unrestricted account. No policy is applied and no sample is executed. This complements the template checks in `tests/Policy.Tests.ps1` and the separate, authorized on-device pilot.

On the isolated Windows runner, `python -B tests/package-demo.py` builds and verifies a fresh self-contained test ZIP, starts its `FamilyPC.exe showcase` on loopback and checks every served public asset against the offline worker. It opens a fictional shared software change and verifies an edit through the packaged dashboard. No Windows service or browser policy is installed.

The native resource test now recreates the per-child family dashboard, all 11 administrator pages, the four My day tabs and the profile or simulation editor every 20 iterations. On an isolated runner request 15 or 60 minutes from the desktop workflow. A successful 60-minute job retains the unsigned review ZIP with its checksum. This workflow never publishes a release.

## Browser behavior

Start `dotnet run --project src/FamilyPC -c Release --no-build -- demo 5094` in a separate console. Use an isolated Playwright CLI profile with installed browsers. Run the following in a POSIX shell.

```sh
playwright-cli -s=family-demo open http://127.0.0.1:5094 --browser=chromium
for suite in controls browser pwa viewer health alerts pc-time
do
    playwright-cli -s=family-demo run-code --filename="tests/$suite.js"
done
playwright-cli -s=family-demo close
```

To test automatic updates, leave the isolated browser session open and run `python3 -B tests/pwa-restart.py family-demo` in a POSIX shell after a Release build. Supply `--cli /path/to/playwright-cli` if needed. The check restarts two disposable loopback showcases on the same random port, waits for the browser’s normal update check while a rule is being edited, then verifies idle reload, route and cache cleanup. Allow about two minutes.

Review each result for an error. The fixtures exercise actual interface controls with fictional data. The alerts check simulates the browser’s push subscription and the dashboard’s response. It verifies renewal, editing and opt-out without using the network for delivery. For the request popup and packaged bridge, follow the [Chrome fixture instructions](../docs/chrome.md#test-the-popup-without-installing-it). Neither registers a real extension or uses a real Windows account.

## Assemble the screenshot gallery

1. Use the synthetic Windows `screens/` output or extract `synthetic-views` from a successful desktop workflow into its own directory. The [Chrome popup fixture](../docs/chrome.md#test-the-popup-without-installing-it) supplies the 16 popup and site cutoff PNGs.
2. Capture the extra phone screens using the plain demo above. Use a completely fresh `showcase` process for each `dashboard.js` run because the test edits the sample rules. For example, start `dotnet run --project src/FamilyPC -c Release --no-build -- showcase 5092` and use the following separate terminal.

```sh
playwright-cli -s=family-phone open http://127.0.0.1:5094 --browser=webkit --device="iPhone 15"
playwright-cli -s=family-phone run-code --filename=tests/preview.js
playwright-cli -s=family-phone goto http://127.0.0.1:5092
playwright-cli -s=family-phone run-code --filename=tests/dashboard.js
# Start a separate fictional showcase on 5093 before the next test.
playwright-cli -s=family-phone goto http://127.0.0.1:5093
playwright-cli -s=family-phone run-code --filename=tests/family.js
# Use a separate fresh showcase for independent switch checks.
playwright-cli -s=family-phone goto http://127.0.0.1:5095
playwright-cli -s=family-phone run-code --filename=tests/family-switches.js
# Use a fresh showcase on 5097 for the profile storage exception.
playwright-cli -s=family-phone goto http://127.0.0.1:5097
playwright-cli -s=family-phone run-code --filename=tests/profile-access.js
playwright-cli -s=family-phone close
python3 -B tests/gallery/build.py screens
```

3. The builder accepts only the 147 named PNGs. It also creates per-interface Markdown pages for browsing the pictures in GitHub. It writes a searchable gallery and a self-contained ZIP under `artifacts/screenshots/gallery`. To exercise search, rendering, navigation and responsive layouts, serve that folder alone with `python3 -m http.server 5096 --bind 127.0.0.1 --directory artifacts/screenshots/gallery`. In another terminal, open that URL in the isolated browser and run `playwright-cli -s=family-gallery run-code --filename=tests/gallery/check.js` with the same session name. Verify the returned count and close the browser. Stop the temporary servers with Ctrl+C.

The [family switch test](family-switches.js) and Windows desktop checks save 21 combinations. They start with everything off, turn off each of the 18 child features and household restore independently, then turn everything back on. Both compare the whole plan after each save, including the other child's definitions.

The [service tests](Checks/ProfileAccessChecks.cs) exercise a timer spanning two profiles while local time differs from UTC. The [USB test](profile-access.js) saves a profile with its own storage restriction. It grants and revokes timers from both parent controls, verifies inheritance and checks the other child’s settings.

For Chromium, repeat the dashboard exercises with a fresh showcase per suite. The family workflow records 21 screens in `artifacts/screenshots/family` and tests profiles, schedules, budgets, both Together charging choices, messages, notifications and selective restore. Use `?skipShots=1` to rerun the family interaction checks without screenshot styling. WebKit writes to `artifacts/screenshots/v2-wk` and Chromium writes to `artifacts/screenshots/v2`. The extra views use `artifacts/screenshots/extras`. Use a physical phone for certificate trust, actual installation, notifications and LAN behavior. Keep genuine household screenshots and deployment data outside this gallery.
