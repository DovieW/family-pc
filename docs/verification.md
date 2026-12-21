# Family PC 0.7.0 preview checks

These results cover [Family PC 0.7.0, its iPhone Home Screen web app and the Chrome 2.2.0 extension](https://github.com/DovieW/family-pc/tree/bbe34f1559b7ba2e1cf563a74956e33903c6007d). Tests used fictional families and disposable storage on December 21, 2026. No Windows service, extension or policy was installed. The [pilot checklist](pilot.md) covers the separate on-device work.

## What passed

| Area | Evidence |
| --- | --- |
| Core and Windows | The [isolated Windows run](https://github.com/DovieW/family-pc/actions/runs/50833373879) passed 833 checks. The clean Linux build passed 784 checks with zero compiler warnings. The tests include concurrent parent edits, pairing roles, child isolation, reminders, weekly reports, history and selective restore. |
| Profile changes | In [2,048 seeded calendars](../tests/Checks/ProfileClocks.cs), the current and next profiles agreed with an independent walk through 2,027,760 quarter-hour slots. There were 650 cases where the next change was more than a week away. [Exact timing examples](../tests/Checks/FamilyTimingChecks.cs) cover long and split vacations, a skipped clock hour, a repeated hour and a one-time profile ending between minutes. Both native child windows showed the date of a future change. |
| Shared time | In [4,096 seeded scenarios](../tests/Checks/SharedClocks.cs), groups of 2–12 participants matched an independent second-by-second calculation. Checks covered reservations, shared extra time, personal and joint allowances, the last available second and each participant's balance. 525,414 seconds were metered across the scenarios. |
| Configurable features | Both parent interfaces saved 21 combinations of the 18 child switches and the household restore switch. [Web](../tests/family-switches.js) and [Windows](../tests/DesktopChecks/ViewsChecks.cs) checks compared the entire saved family, including the other child's rules. The [documentation check](../tests/check-docs.py) validated 63 individual settings, both family examples and the local links. |
| USB exceptions | [Approval and expiry](../tests/Checks/ProfileAccessChecks.cs) were checked across a profile boundary, a difference between the PC clock and UTC, an import and an early revocation. A guest's USB restriction still applied in Together. The [phone exercise](../tests/profile-access.js) checked that ending a temporary exception preserved Everyday. |
| Web app | All 11 browser suites passed in both Chromium and WebKit. Both detected a server update while a draft was open, preserved the draft and refreshed after it closed. The downloaded [147-screen gallery](https://github.com/DovieW/family-pc/tree/preview/screens-0.7) matched every local file. Both browsers decoded every image and displayed the gallery at seven widths using a local server. Opening the gallery by double-click remains untested. |
| Chrome | Thirteen JavaScript tests passed. The [packaged extension exercise](../tests/chrome/roundtrip.js) used simulated Chrome APIs with native message framing, a real local pipe and SQLite. It checked open-tab cutoffs, a return after approval, request reasons, a decline and profile and category approvals. A website grant alone left an exhausted Videos category blocked. Approving 30 more minutes from the cutoff page reopened the site without changing Games or regular time. |
| Windows integration | The runner compared the network identifiers with the Windows SDK, submitted IPv4 and IPv6 filters in a temporary transaction, aborted it and verified cleanup. It checked AppLocker decisions offline for the child and an unrestricted user. Recovery, update activation and Chrome registration used disposable fixtures. |
| Packaging | The Windows runner opened the unsigned ZIP on loopback, verified all 19 public assets, read four fictional software events and saved a parent edit. See [package verification](#preview-file-checksums) for file checks and build differences. |
| Mutation testing | The tests detected 744 of 746 generated changes. Two equivalent changes remain visible. For each of the [seven confirmed product bugs](mutation-testing.md), the regression test failed on the original code and passed on the fix. One was new in this preview. Ordinary review found the issues with USB profile approvals, shared countdowns and the next profile after long vacations. |

## Local activity and memory

The [31-day simulation](../tests/Checks/Endurance.cs) advanced a test clock in five-second steps. The harness kept sampling after simulated limits to exercise every hour and did not lock a workstation. The [Windows runner](https://github.com/DovieW/family-pc/actions/runs/50833373879) also passed a simulated day with 17,280 worker ticks, 5,760 writes, 1,440 reads and 480 timeline intervals.

- The final Linux run used a temporary SQLite file in memory-backed storage. It completed 535,680 worker ticks, 178,560 writes and 44,640 reads in 1,213 seconds. All 14,880 timeline intervals matched the expected profiles, categories and websites. Of 2,228,280 active seconds, 1,488,000 were exempt. The other 740,280 counted toward both regular time and the shared cap.
- The database passed its integrity check and its main file reached 5.01 MiB. Across 744 hourly samples, handles went from 88 to a maximum of 93. Managed memory after garbage collection stayed at or below the first sample of 4.52 MiB. Private memory peaked 37.9 MiB above the first sample.
- Two earlier simulations received a termination signal after 426 and 119 complete simulated hours. Both saved databases passed read-only integrity and foreign-key checks. Each child's daily totals agreed across activity, category and timeline records. Chrome seconds also matched the site and visit records. An independent disk run with the earlier [5e646f8 build](https://github.com/DovieW/family-pc/tree/5e646f8831c783c2652b16d3fcb53f9f1e0a2258) completed all 744 hours in 5,371 seconds with the same active time. The partial simulations and an interrupted mutation run are excluded from the passing counts.

A loopback showcase on Linux answered 6,000 dashboard requests. In six batches of 1,000 requests, the median response took 3.89–5.16 ms and the 95th percentile took 4.38–8.04 ms. Each batch ended with 230 file descriptors. Resident memory was 116.5 MiB after the final batch. This measures the local demo with fictional history. It excludes home Wi-Fi and physical phone latency.

## Native desktop resource checks

The [Windows exercise](../tests/DesktopChecks/SessionExercise.cs) sampled the real native windows after warmup. It alternated individual and Together views, reopened all 11 administrator pages and the four My day tabs, and encoded synthetic frames. Separate checks exercised 1,000 interface updates and 300 synthetic frames. The last two runs used the same application revision on separate runners.

| Run | Process handles | GDI objects | Managed memory at start and finish |
| --- | ---: | ---: | ---: |
| [15 minutes, ef899e0](https://github.com/DovieW/family-pc/actions/runs/50812460349) | 404 → 408 | 91 → 84 | 2.52 → 2.37 MiB |
| [60 minutes, d703bed](https://github.com/DovieW/family-pc/actions/runs/50815858673) | 404 → 408 | 91 → 84 | 2.49 → 2.39 MiB |
| [60 minutes, 5e646f8](https://github.com/DovieW/family-pc/actions/runs/50818534557) | 404 → 405 | 92 → 85 | 2.57 → 2.41 MiB |
| [60 minutes, 67d45d4](https://github.com/DovieW/family-pc/actions/runs/50825536191) | 404 → 405 | 92 → 85 | 2.56 → 2.40 MiB |
| [60 minutes, 2c287f8](https://github.com/DovieW/family-pc/actions/runs/50832137338) | 404 → 405 | 92 → 85 | 2.56 → 2.40 MiB |
| [60 minutes, bbe34f1](https://github.com/DovieW/family-pc/actions/runs/50833373879) | 404 → 405 | 92 → 85 | 2.57 → 2.42 MiB |
| [15 minutes, bbe34f1](https://github.com/DovieW/family-pc/actions/runs/50847387665) | 404 → 408 | 92 → 85 | 2.56 → 2.41 MiB |

In the final 60-minute run, private memory was 64.9 MiB after warmup, peaked at 100.3 MiB in the samples and finished at 90.0 MiB. The process used 101.5 CPU seconds over 1,772 cycles. The last three readings were 90.0, 90.1 and 90.0 MiB, higher than the 44.8 MiB at the end of the previous build’s hour.

A 15-minute repeat on a fresh runner started at 47.2 MiB, peaked at 52.6 MiB and ended at 44.6 MiB. It did not reproduce the higher private memory use. The cause of the variation remains unknown. All samples stayed within the test thresholds. An hour of sampling cannot rule out a slower leak on a household PC. See [how to repeat the checks](../tests/README.md).

## What still needs a real PC and phone

Verify separate standard and administrator accounts, actual launches, network access, removable storage, browser management, time warnings, locking, cold boot, recovery and physical screen sharing. Try pairing, local HTTPS trust, Add to Home Screen and notification delivery on the intended iPhone. The tests used no real push provider or production signing key.

At zero regular time, check that an ordinary desktop locks. Only a [verified restricted offline workspace](family.md#how-time-works) can keep an approved offline app open. A website exemption alone cannot keep the session unlocked. The Chrome meter and open-tab cutoff require a working reporter. Edge receives navigation rules only. Keep the existing filter in place until the required controls pass on the actual machine.

## Preview file checksums

The Windows runner and a clean Linux export each produced a Windows ZIP with 491 files. On both, five guides, 14 support scripts and all 19 web assets matched the source after normalizing text line endings. All 30 compressed web assets expanded to their originals. The Chrome bundle matched byte for byte across builds.

The package check initially rejected a stale local build with a dependency manifest from 0.6.0. Restoring locked dependencies from the local cache fixed the build. A separate checker verified the rebuilt package with temporary test keys and rejected missing release metadata.

These SHA-256 values identify the unsigned [Windows inspection copy](https://github.com/DovieW/family-pc/actions/runs/50833373879) and the Chrome bundle. Rebuilding a Windows ZIP can change its file dates and digest. Both Windows archives were built from the same revision using locked dependencies. The test workflow does not publish an update. Only a separately signed release is eligible for automatic deployment.

| File | SHA-256 |
| --- | --- |
| `FamilyPC-win-x64.zip` from Windows | `6e37cb219930211b4d58f2d2fda3767b4ffb548d1bdb62631e33f461f6619848` |
| `FamilyPC-win-x64.zip` from the clean Linux export | `db8a2125313902047fe2362e7b4814a9628a0d04fefcf94cb94959b094cd13de` |
| `family-pc-chrome-2.2.0.zip` | `fb380981c6a17481852ce52f3b1492ead7625fccf0630087d8c369b7ef415e51` |
