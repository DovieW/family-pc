# What mutation testing actually found

**3 distinct product bugs found and fixed through mutation testing.** The [machine-readable ledger](../tests/Mutations/findings.json) is the source of the count. It has one entry per underlying defect. Each entry points to the test commit that failed on the original production code and the fix that made it pass. The [regression cases](../tests/Checks/MutationRegressions.cs) use fictional profiles and a temporary SQLite database.

| ID | What prompted the check | Reproduced on the original program | Correction |
| --- | --- | --- | --- |
| MT-001 | Changing how elapsed time was rounded passed the old tests. | Four polls spanning 20 seconds recorded 18 seconds. A 15.001-second gap was charged as 15 seconds. | Validate the exact interval first and carry fractions within an active session. |
| MT-002 | Changing date order and broadening the day query both passed. | The Thai calendar wrote 2569-12-21 for 2026-12-21. Reading under a Gregorian calendar hid activity and returned a future first day. | Use invariant Gregorian date keys throughout SQLite. |
| MT-003 | A 14-minute USB grant passed a test for a 15-minute grant. | Approving a pending request after a permanent allowance replaced it with an expiring grant. | Record the approval and keep the permanent allowance. |

All three have a [failing reproduction](https://github.com/DovieW/family-pc/commit/3b293bfc3b4a333700154a1f1df9e854a7a5c21f) and [passing fix](https://github.com/DovieW/family-pc/commit/77aa28cec020c15cb71f9bc1190e44923fbc6e6e). The timing symptoms share a cause. A follow-up test for duplicate timestamps also belongs to MT-001. Ambiguous application suffixes were tightened as a precaution. The PC health refresh and service recovery fixes came from ordinary review. None of these add to the count.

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

| Run on December 20, 2026 | Detected | Survived | Did not compile | Timeout or runner error |
| --- | ---: | ---: | ---: | ---: |
| [Initial tests](https://github.com/DovieW/family-pc/commit/c9faed83efab10e15e5243c8ebb435fe506cff2b) | 149 | 95 | 14 | 0 |
| Expanded tests and three defect replays | 253 | 1 | 15 | 0 |
| With service recovery checks | 255 | 1 | 15 | 0 |
| With Chrome requests, Incognito and URL list checks | 279 | 1 | 15 | 0 |
| First pass with child, computer and repository controls | 317 | 3 | 15 | 0 |
| Expanded settings and popup checks | 331 | 1 | 15 | 0 |

The operator set grew between runs. The last run detected 331 of 332 compilable changes. The settings pass added tests for a missing profile value in a complete roster and the enforcement flag of a disabled Chrome popup. These were coverage gaps. The original checks were correct. An ordinary review also found that Today could show the previous app until the next worker report after tracking was disabled. That fix is outside the ledger. A surviving change in an earlier Chrome run led to a stricter test distinguishing oversized messages from incomplete input. The original implementation passed that test, so the finding count stays at three. The remaining change replaces `StartHour < EndHour` with `StartHour <= EndHour`. It changes behavior only when the hours are equal, which the update settings validator rejects. The report keeps the survivor visible.

The scope includes account rules, time, SQLite history, requests, app decisions, synthetic display transport and session timing, service failures and quiet windows. Linux additionally checks the close mode of temporary SQLite file handles. These results do not measure the Windows policy engine, desktop capture on real hardware, all application code, SwiftUI or browser coverage.
