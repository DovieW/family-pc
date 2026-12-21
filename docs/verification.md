# Family PC 0.6.0 preview checks

We tested [Windows build 26307ba and Chrome 2.1.0](https://github.com/DovieW/family-pc/tree/26307ba3dd530f5e3ea74966a326e89038cbd17b) on December 21, 2026 with fictional users. No services, extensions or Windows policies were installed. Follow the [pilot checklist](pilot.md) before relying on these controls.

## What passed

| Area | Evidence |
| --- | --- |
| Windows | The [Windows run](https://github.com/DovieW/family-pc/actions/runs/50750126337) passed 655 checks. It matched the filtering identifiers to the Windows SDK, submitted IPv4 and IPv6 filters to Windows in a transaction, then aborted it and verified cleanup. The offline AppLocker evaluator checked both child and administrator decisions. |
| Desktop and Live View | The same run exercised 1,000 interface updates and encoded 300 synthetic frames. It checked local and effective application policy comparisons, protection status before accepting updates and recovery after a simulated failure. |
| Packages | The Windows runner opened a self-contained ZIP on loopback and verified 18 web assets, four software events and a saved parent edit. A separate clean build produced the same 487 Windows files apart from generated last-modified dates. The Chrome ZIP matched byte for byte. |
| Updates | A clean build exposed a missing Windows desktop runtime dependency and a stale reference to an older shared library in a previously restored checkout. Both were corrected. The package verifier rejected both stale archives and three fixtures with mixed components. The current package passed with disposable test verification material. |
| Local service | 606 Linux checks passed. A separate [31-day simulation](../tests/Checks/Endurance.cs) ran 535,680 five-second steps, 178,560 SQLite writes and 44,640 report reads. Database integrity, archived totals and website durations matched. The final run took 654 seconds. Peak growth over the first hourly sample was five handles, 7,816 bytes of managed memory and 31.9 MiB of private memory. Windows also passed a simulated day. |
| Interrupted simulations | Two test processes received a termination signal after 257 and 685 simulated hours. Both databases passed a read-only SQLite integrity check. Each account’s hourly total agreed with the test clock through the last saved sample. Chrome totals matched both the site and visit records. These runs are excluded from the completed simulation count. |
| Browser | Eleven JavaScript tests passed. Seven dashboard suites passed in both Chromium and WebKit, including notices, session controls, offline launch and timestamps across time zones. Both detected a server update, kept a draft intact and refreshed the app after the draft closed. |
| Chrome | The [packaged extension exercise](../tests/chrome/roundtrip.js) used simulated Chrome APIs, a real local pipe and temporary SQLite storage. It verified an open-tab cutoff, a child request, approval in the parent app and a return to the site. |
| Mutation testing | Tests detected 551 of 553 generated changes. Two equivalent changes remain in the report. The [six verified bugs](mutation-testing.md) were each replayed against their original and fixed code. The two packaging findings came from normal build checks and are excluded from this count. |

## Native desktop resource checks

The [exercise](../tests/DesktopChecks/SessionExercise.cs) displayed fictional child and parent dashboards, opened settings, encoded test frames and sampled resources after warmup. These runs cover earlier commits in the same development cycle. The 15-minute run used the same native dashboard code as the preview.

| Run | Process handles | GDI objects | Managed memory at start and finish |
| --- | ---: | ---: | ---: |
| [60 minutes, af0e060](https://github.com/DovieW/family-pc/actions/runs/50742173611) | 400 → 405 | 76 → 73 | 1.89 → 1.87 MiB |
| [15 minutes, 69af4e0](https://github.com/DovieW/family-pc/actions/runs/50747705902) | 400 → 404 | 76 → 73 | 1.89 → 1.87 MiB |

Both runs stayed within the test thresholds. During the hour-long run, private memory began at 31.2 MiB, peaked at 47.8 MiB in the samples and ended at 41.8 MiB. The process used 28.8 CPU seconds over 1,810 cycles. A longer observation on the intended hardware is still needed. A passing run cannot rule out a slow leak. See [how to repeat these checks](../tests/README.md).

## What still needs a real PC and phone

Verify account separation, actual launches and network access, removable storage, Chrome management, cold boot, recovery, local certificate trust, notifications and physical screen sharing. The Chrome meter and open-tab cutoff depend on a functioning extension. Edge receives navigation rules only. The tests used no real push provider or production signing key. Keep the current filter until each required control passes in person.

## Preview file checksums

These SHA-256 values identify the unsigned inspection copies from this run. A new ZIP can have different file dates and a different digest. Only a separately signed release is eligible for automated updates.

| File | SHA-256 |
| --- | --- |
| `FamilyPC-win-x64.zip` | `9a951c5dab7c56e0f0a0dff7784c5f62d985e7d07019381d82bb9ebab49e9e7c` |
| `family-pc-chrome-2.1.0.zip` | `0630c6fd830e759416c6a16a3ffbbbce847d040ebd0bb5fbf3fd35c5e70908f0` |
