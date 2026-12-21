# Family PC

Manage a shared Windows PC from an iPhone Home Screen app on home Wi-Fi, or use the native Windows administrator dashboard. Children get their own **My time** dashboard. The computer hosts the HTTPS app, stores history locally in SQLite and applies rules while the phone is offline.

<p>
  <img src="docs/preview/today.png" width="30%" alt="A fictional child's active time and controls">
  <img src="docs/preview/request.png" width="30%" alt="Reviewing a request for temporary website access">
  <img src="docs/preview/live.png" width="30%" alt="A synthetic Windows display in Live View">
</p>

**Preview build.** See the [0.6.0 test results and package checksums](docs/verification.md). Start with separate standard accounts and an unrestricted recovery administrator. Test each control on the actual PC before retiring an existing filter. The [pilot checklist](docs/pilot.md) includes recovery steps.

## See the interfaces

| Interface | Examples with fictional data |
| --- | --- |
| Parent on Wi-Fi | [Today](docs/preview/today.png) · [Reply to a request](docs/preview/request.png) · [Live View](docs/preview/live.png) · [Phone alerts](docs/preview/alerts.png) · [Open a software alert](docs/preview/program-notice.png) |
| Rules and history | [Child controls](docs/preview/controls.png) · [Split schedule](docs/preview/calendar.png) · [Programs](docs/preview/programs.png) · [Software changes](docs/preview/program-changes.png) · [Day](docs/preview/history.png) · [Compare periods](docs/preview/compare.png) · [Visits](docs/preview/visits.png) |
| Windows administrator | [Overview](docs/preview/parent.png) · [Protection status](docs/preview/protection.png) · [Software history](docs/preview/software-history.png) · [Review settings](docs/preview/review.png) |
| Child | [My time](docs/preview/child.png) · [Chrome popup](docs/preview/chrome.png) · [Website time is up](docs/preview/website-time.png) · [Sharing invitation](docs/preview/prompt.png) |

## Family controls

- **Schedule and time** support weekday and weekend defaults, multiple daily openings, date exceptions, budgets, bonuses, pause, warnings and idle lock. Choose recent input, input plus detected foreground playback, or all unlocked time.
- **Requests** cover time, websites, apps, internet access for an app, USB storage and help installing software. A child can see pending items, remind a parent and read replies. Parents can grant temporary or permanent access, end a timer early and review previous decisions. The PC can submit a time request at cutoff. Extra-time requests close at local midnight. Other requests stay open. An adult still chooses and runs any installer.
- **Websites** use per-child Chrome and Edge URL policies. Chrome Incognito and Guest have separate switches. The optional [Chrome extension](docs/chrome.md) adds requests, site time, reporting status and configurable domain or detailed URL and page-title history. Website budgets depend on active Chrome reports. With enforcement on, the extension can stop already-open Chrome tabs when a site runs out of time. The child can request extra time from that screen.
- **Programs** have foreground limits and a local inventory. Both parent dashboards show detected installs, updates and removals separately for the computer and the selected child. A phone can opt into program alerts. With separate administrator approval, a reviewed AppLocker template restricts launches and installers, and Windows Filtering Platform limits internet to approved executable paths. Removable storage has its own control. Verify the real Windows results in both child and administrator accounts.
- **Protection status** separates saved intent, Windows policy writes, live reports and unavailable controls. Recovery can restart the visible companion, return a child to sign-in if that companion stays offline, or suspend Chrome connections if required reporting fails. Time-limited parent exceptions are available.
- **Live View** shares the selected display of an enrolled child with visible status and a Stop control. The default local sharing choice lasts until stop, lock or a user switch. A parent can require a local invitation on each visit or disable sharing. No recording, audio capture, remote input or administrator screen sharing.
- **Continuity** includes automatic Windows services, an optional signed updater with a quiet window and rollback, local certificate renewal and verified encrypted snapshots. Before accepting an update the supervisor checks the new worker’s reports for enabled protections. Status checks cover power, the SSH listener, Tailscale and Codex startup. Dated remote checks prompt the administrator to retest access. Those administration tools are managed separately.

## Where the data goes

**Usage history stays on the PC indefinitely.** The active database has no age-based purge. Snapshot rotation affects backup copies only. Optional detailed Chrome history filters known sensitive fields. Addresses and titles can still contain private information. Children see which activity is recorded. Optional hardware status counts devices without opening a camera or identifying people.

The iPhone uses trusted local HTTPS and a single-use pairing code. The Home Screen app caches public interface files only. It needs the PC for current activity, controls and Live View. Opt-in [Web Push alerts](docs/windows.md#opt-in-to-phone-alerts) use the browser push service and outbound internet. Detailed alerts can include a child’s name and domain or program. Full URLs, titles and screen content stay out of notifications.

Both parent dashboards edit the same local rules. The [settings reference](docs/settings.md) covers per-child and computer options, defaults and dependencies. An administrator can export long-term rules to a private repository, compare every change and apply a reviewed version manually. Keep household names, Windows identities, deployment details, keys, pairing records, actual settings and history out of this public checkout.

## Try it without installing

With the .NET 10 SDK, run a loopback demonstration from the checkout.

```sh
dotnet run --project src/FamilyPC -- showcase 5092
```

Open [the sample household](http://127.0.0.1:5092). The showcase uses invented data, a synthetic desktop and temporary storage. Stop the process with Ctrl+C to discard changes. The simpler `demo` mode runs on port 5077 by default. Neither mode registers a Windows service or sends real alerts.

## Set up and verify

Start with the [Windows and iPhone guide](docs/windows.md) and [pilot checklist](docs/pilot.md). The maintained phone interface uses Safari’s [Add to Home Screen](https://support.apple.com/guide/iphone/open-as-web-app-iphea86e5236/ios) and **Open as Web App**. It needs no App Store publication or Apple developer account.

```sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet run --project tests/Checks -c Release --no-build
dotnet run --project tests/Mutations -c Release --no-build
python3 -B tests/check-docs.py
node --test tests/notice.test.mjs tests/chrome/*.test.mjs
python3 -B ops/Build-Chrome.py
```

Read the [mutation record](docs/mutation-testing.md) for confirmed product bugs, historical reproductions and coverage limits. The isolated [Windows desktop checks](https://github.com/DovieW/family-pc/actions/workflows/desktop.yml) exercise application logic, Windows UI, synthetic display frames, disposable registry keys, policy fixtures, update recovery and an accelerated day of SQLite activity. The [verification guide](tests/README.md) describes longer runs, browser checks and creating a gallery. Signing a real release, installing a service, enrolling Chrome, testing a physical display and confirming effective restrictions on a household PC are separate operations.
