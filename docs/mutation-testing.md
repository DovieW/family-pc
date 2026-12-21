# What mutation testing actually found

**7 distinct product bugs found and fixed through mutation testing.** The [machine-readable ledger](../tests/Mutations/findings.json) is the source of the count. It has one entry per underlying defect. Each entry points to the test commit that failed on the original production code and the fix that made it pass. The [rule regressions](../tests/Checks/MutationRegressions.cs) and [alert regressions](../tests/Checks/AlertChecks.cs) use fictional profiles and temporary SQLite databases.

| ID | What prompted the check | Reproduced on the original program | Correction |
| --- | --- | --- | --- |
| MT-001 | Changing how elapsed time was rounded passed the old tests. | Four polls spanning 20 seconds recorded 18 seconds. A 15.001-second gap was charged as 15 seconds. | Validate the exact interval first and carry fractions within an active session. |
| MT-002 | Changing date order and broadening the day query both passed. | The Thai calendar wrote 2569-12-21 for 2026-12-21. Reading under a Gregorian calendar hid activity and returned a future first day. | Use invariant Gregorian date keys throughout SQLite. |
| MT-003 | A 14-minute USB grant passed a test for a 15-minute grant. | Approving a pending request after a permanent allowance replaced it with an expiring grant. | Record the approval and keep the permanent allowance. |
| MT-004 | Changing permission extension and expiry boundaries passed the earlier checks. | Extending an active 15-minute website allowance to 30 minutes queued a false revocation alert. | Record one extension and advance the deadline together. See the [failing test](https://github.com/DovieW/family-pc/commit/660a57b65184329874bb004528a19b78b0c5d579) and [fix](https://github.com/DovieW/family-pc/commit/682db738b9016e924f9106e8a85a20da4e0cc688). |
| MT-005 | Removing the cutoff for muted alerts still passed. The test provider was expiring the subscription a second time. | After HTTP 410 the phone reused the expired address. The PC reported it as subscribed again. | Replace the address in the [web app](../tests/alerts.js) and reject known expired addresses on the PC. See the [failing tests](https://github.com/DovieW/family-pc/commit/2b01b0ba5f491a2e1f686086d44c0969e2c3f522) and [fix](https://github.com/DovieW/family-pc/commit/6573de325d7004070209be79d9fb3eee422795e4). |
| MT-006 | Removing the stale time alert filter passed because the test phone was still in quiet hours. This prompted a retry across local midnight. | Five failed attempts on yesterday’s time request left only one attempt for a new website request. Its first temporary failure discarded the alert. | Keep the retry count with its individual event or test through worker restarts. See the [failing test](https://github.com/DovieW/family-pc/commit/10ff525e9bd844e09e6643512d87d013b746174f) and [fix](https://github.com/DovieW/family-pc/commit/cf3d96c1a69c28b1b2e5758e32a1d534f59526eb). |
| MT-007 | Weakening participant checks still passed. | A Together request could include a sibling with recording disabled. It reached a parent who could never approve it. | Use the same eligibility check at selection, submission, approval and metering. See the [failing test](https://github.com/DovieW/family-pc/commit/0355505268a8f36b95d5b1f0c4a6452242456727) and [fix](https://github.com/DovieW/family-pc/commit/a4cc3d24d49f8863864f12eaba95568cfca68170). |

The first three have a [failing reproduction](https://github.com/DovieW/family-pc/commit/3b293bfc3b4a333700154a1f1df9e854a7a5c21f) and [passing fix](https://github.com/DovieW/family-pc/commit/77aa28cec020c15cb71f9bc1190e44923fbc6e6e). The timing symptoms share a cause. A follow-up test for duplicate timestamps also belongs to MT-001. Ambiguous application suffixes were tightened as a precaution. The PC health refresh and service recovery fixes came from ordinary review. None of these add to the count.

## Counting a finding

1. Start with green tests on the unmodified build and identify a surviving change.
2. Reproduce a real incorrect result on unchanged production code with a new deterministic test. Keep that test commit so the failure can be reproduced.
3. Fix the production code, rerun the same regression and retain both commit IDs. Link a new entry to its survivor and to the observed and expected behavior.
4. Give its passing regression a unique `MT-NNN` label followed by two spaces. Add an isolated replay in [Mutations.cs](../tests/Mutations/Mutations.cs). The full runner checks that each label passes on the baseline and fails on a changed copy. Review causality and duplicates before adding an entry. A runner cannot decide those on its own.

A killed mutant means a test detected an artificial change. A surviving mutant may expose a test gap, an equivalent change or a real bug. Repeated runs, invalid changes, timeouts and test improvements alone never increment the ledger.

## Reproduce a run

From the repository root with the .NET 10 SDK, use a release build. The runner uses the Roslyn compiler shipped with the SDK.

```sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run --project tests/Checks -c Release --no-build
dotnet run --project tests/Mutations -c Release --no-build
```

To focus on one source file, append `-- Meter` to the last command. To read the current count, run `jq length tests/Mutations/findings.json`. The runner prints the path of a timestamped JSON file in `artifacts/mutations/`. Each report includes counts, reproduced IDs, source locations, edits and the first failure for each change. Reports stay outside Git.

To check the historical evidence independently, run `python3 tests/Mutations/audit.py` on a trusted clone with full Git history and the restored packages in the local NuGet cache. It validates that the reproduction commit left production code unchanged, exports the same tests for both source revisions and checks the named failures and passes. It runs from temporary folders without changing your checkout or fetching packages.

The runner checks the original build and a clean recompilation of each target. It changes a single expression or SQL fragment in memory, writes a disposable assembly and launches a new test process per change. Four workers at most use independent copies. Only test assemblies, runtime configuration and the platform SQLite library enter those folders. Signing material, profiles and real activity stay out. The fast test path omits live HTTP checks and release key generation. The ordinary suite runs them separately.

## Recorded runs on Linux

| Run | Detected | Survived | Did not compile | Timeout or runner error |
| --- | ---: | ---: | ---: | ---: |
| [Initial tests](https://github.com/DovieW/family-pc/commit/c9faed83efab10e15e5243c8ebb435fe506cff2b) | 149 | 95 | 14 | 0 |
| Expanded tests and three defect replays | 253 | 1 | 15 | 0 |
| With service recovery checks | 255 | 1 | 15 | 0 |
| With Chrome requests, Incognito and URL list checks | 279 | 1 | 15 | 0 |
| First pass with child, computer and repository controls | 317 | 3 | 15 | 0 |
| Expanded settings and popup checks | 331 | 1 | 15 | 0 |
| Version 2 settings, recovery, upgrades and four defect replays (Dec 21 UTC) | 422 | 2 | 20 | 0 |
| Disk space checks for backup and recovery | 427 | 2 | 20 | 0 |
| Alert delivery and importing muted settings, before MT-005 | 438 | 3 | 20 | 0 |
| Expired phone subscription recovery and five verified replays | 440 | 2 | 20 | 0 |
| Chrome budgets, program history, service diagnostics and activation checks | 495 | 8 | 20 | 0 |
| Profile, deadline, subscription and overnight test improvements | 501 | 2 | 20 | 0 |
| Per-event notification retry tracking and six verified replays | 502 | 2 | 20 | 0 |
| Program notification preferences and delivery retries | 511 | 3 | 20 | 0 |
| Check opt-out on a phone waiting for another delivery attempt | 515 | 2 | 20 | 0 |
| Mutate individual choices and elapsed intervals | 549 | 4 | 0 | 0 |
| [Exercise failed frames and overlapping recovery windows](https://github.com/DovieW/family-pc/commit/69af4e0) | 551 | 2 | 0 | 0 |
| Initial profile and budget rules, including the survivor that prompted MT-007 | 602 | 33 | 3 | 0 |
| Participant checks, schedule edges and temporary credit tests | 666 | 22 | 0 | 0 |
| Profile cutoffs, alert routing and simulator access | 709 | 2 | 0 | 0 |
| [Together approval and reloaded balances](https://github.com/DovieW/family-pc/commit/d703bed) | 711 | 2 | 0 | 0 |
| [Simultaneous pool use and local clock changes](https://github.com/DovieW/family-pc/commit/c9f5c6d) | 721 | 2 | 0 | 0 |
| [Hosting, joining and weekly totals](https://github.com/DovieW/family-pc/commit/5e646f8831c783c2652b16d3fcb53f9f1e0a2258) | 726 | 2 | 0 | 0 |
| [Timers for profile-specific USB blocks](https://github.com/DovieW/family-pc/commit/67d45d4db5e231141bf96a20ee09b7f56d66f337) | 737 | 3 | 0 | 0 |
| [Timers spanning profile changes in PC local time](https://github.com/DovieW/family-pc/commit/a3fd7d2a9894aad4c60d72cd12e5f3546c91f619) | 739 | 2 | 0 | 0 |
| [Next profile, long vacations and skipped clock hours](https://github.com/DovieW/family-pc/commit/bbe34f1559b7ba2e1cf563a74956e33903c6007d) | 744 | 2 | 0 | 0 |

In MT-005 the simulated provider kept returning HTTP 410 after the expiry case. That fixture problem prompted a check of what happens if the actual app posts the same address again. Both the original server and the browser reproduced the incorrect result. The test provider now accepts a new address and verifies delivery of the first event after unmuting. Only the product failure counts.

In the first family rules run, changing the participant eligibility check still passed. A new test on unchanged code submitted a request including a sibling whose activity recording was off. The parent could see that request but could never approve it. This is MT-007, the only new mutation-led product bug in 0.7.0. The separate fixes for pooled countdowns and clock changes came from ordinary review. The private configuration checker also found an issue independently.

Review also found that a timed USB approval could leave storage blocked during Homework when Everyday allowed it. The [regression](../tests/Checks/ProfileAccessChecks.cs) reproduced it before the fix. A later surviving mutation showed a gap in that test. The added case grants USB at 13:50, starts Homework at 14:00 and checks the 14:05 expiration with the PC five hours behind UTC. This detects both a missing timer and a profile chosen in the wrong time zone. The unmodified code passed the new case, so it adds no finding.

A separate check found that the next change could disappear after a long vacation when the weekly schedule continued the same profile. The rule still applied at the right time. We corrected the preview and advance warning, then added [calendar cases](../tests/Checks/FamilyTimingChecks.cs) and five mutations. The tests caught all five. This finding also came from ordinary review.

The runner now makes focused changes to the choice of participant, the funding source, calendar and permission boundaries, and weekly totals. All 746 changes in the latest run compiled. The two survivors have equivalent outcomes.

- In `Control.TemporaryStorage`, a grant with exactly the same deadline either returns immediately or sets the deadline to its existing value. The regression tests also exercise shorter, longer and permanent approvals.
- In `UpdateSettings.InWindow`, the explicit equality case returns false before the comparison of start and end hours. The validator also rejects an equal start and end.

The runner keeps both survivors visible. The tests first caught a real premature USB expiry in MT-003. Preserving an already longer timed allowance, a stale activity label, and other issues found during ordinary code review are outside the mutation count.

These targeted runs do not measure complete application coverage. In particular they do not run Windows policy enforcement, physical display sharing or browser interactions. The [pilot checklist](pilot.md) covers those separate checks.
