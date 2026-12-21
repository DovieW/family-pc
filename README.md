# Family PC

Set rules for each child on a shared Windows PC. Parents can use the native Windows dashboard or the iPhone Home Screen web app over home Wi-Fi. Children get **My time** and **My day** to check their access and ask for changes. The PC hosts the app, stores history in SQLite and applies the rules while the phone is offline.

**Native iOS development is permanently deferred.** All iPhone features, tests and releases belong to the [Home Screen progressive web app (PWA)](docs/windows.md#pair-the-phone).

[Browse all 147 screens](https://github.com/DovieW/family-pc/tree/preview/screens-0.7) · [Download the offline gallery](https://github.com/DovieW/family-pc/archive/refs/heads/preview/screens-0.7.zip) · [Try a fictional household](#try-it-without-installing)

<p>
  <img src="docs/preview/today.png" width="31%" alt="Time left and parent controls">
  <img src="docs/preview/profiles.png" width="31%" alt="A child's weekly Homework and Free time profiles">
  <img src="docs/preview/together.png" width="31%" alt="Separate personal balance and shared session countdown">
</p>

**0.7.0 preview.** Read the [test results and limitations](docs/verification.md) and [pilot checklist](docs/pilot.md). Start with a separate standard account for each child and an unrestricted recovery administrator. Verify each control on the intended PC before retiring an existing filter.

## Set up family rules

For example, create a 45-minute Games budget. Schedule Homework from 2 to 4 pm with Games blocked. If a child spends 20 minutes playing before Homework, 25 minutes remain when Free time begins. A parent can approve a one-time profile change without rewriting the weekly schedule.

The [family guide](docs/family.md) walks through setup on both parent dashboards. Each child can have different profiles, assignments, categories, request permissions and sharing options. The new features start off. Long-term rules can be stored in a private settings file.

<p>
  <img src="docs/preview/my-day.png" width="46%" alt="Child dashboard with schoolwork, games, videos and shared time">
  <img src="docs/preview/admin-groups.png" width="52%" alt="Windows administrator dashboard for shared screen time">
</p>

## See the interfaces

The [gallery](https://github.com/DovieW/family-pc/tree/preview/screens-0.7) includes 67 phone screens, 51 Windows administrator screens, 13 child screens and 16 Chrome views. To search offline, unzip the [gallery download](https://github.com/DovieW/family-pc/archive/refs/heads/preview/screens-0.7.zip) and open `index.html`.

| Interface | Examples with fictional data |
| --- | --- |
| Parent on Wi-Fi | [Today](docs/preview/today.png) · [Reply to a request](docs/preview/request.png) · [Live View](docs/preview/live.png) · [Phone alerts](docs/preview/alerts.png) · [Open a software alert](docs/preview/program-notice.png) |
| Family tools | [Profiles](docs/preview/profiles.png) · [Activity budgets](docs/preview/categories.png) · [Together](docs/preview/together.png) · [Rule simulator](docs/preview/simulator.png) · [Weekly digest](docs/preview/digest.png) |
| Rules and history | [Child controls](docs/preview/controls.png) · [Split schedule](docs/preview/calendar.png) · [Programs](docs/preview/programs.png) · [Software changes](docs/preview/program-changes.png) · [Day](docs/preview/history.png) · [Compare periods](docs/preview/compare.png) · [Visits](docs/preview/visits.png) |
| Windows administrator | [Overview](docs/preview/parent.png) · [Profile editor](docs/preview/admin-profile.png) · [Shared time](docs/preview/admin-groups.png) · [Protection status](docs/preview/protection.png) · [Software history](docs/preview/software-history.png) · [Review settings](docs/preview/review.png) |
| Child | [My time](docs/preview/child.png) · [My day](docs/preview/my-day.png) · [Watching together](docs/preview/my-day-together.png) · [Sharing invitation](docs/preview/prompt.png) |
| Chrome | [Ask to switch profiles](docs/preview/chrome-family.png) · [Chrome popup](docs/preview/chrome.png) · [Website time is up](docs/preview/website-time.png) |

## Family controls

- **Profiles** inherit Everyday settings. Override selected rules for specific weekdays, vacations or a single timed session. Preview a draft against a date, program, site, internet access or USB before saving.
- **Activity budgets** follow the child across profiles. Exempt schoolwork can be measured separately. At zero regular minutes the session locks unless the PC can [verify a restricted offline workspace](docs/family.md#how-time-works).
- **Shared screen time** supports a cap with reservations, a pool of extra minutes or a parent-approved Together session. Parents choose between charging once to the joint allowance or charging each participant. Everyone's restrictions apply.
- **Parent tools** explain restrictions, show an activity timeline and compare weeks. Both parents can manage rules, send messages, review decisions and selectively restore settings when enabled. A Windows administrator manages parent identities and pairing.
- **Schedule and time** support weekday and weekend defaults, multiple daily openings, date exceptions, budgets, bonuses, pause, warnings and idle lock. Choose recent input, input plus detected foreground playback, or all unlocked time.
- **Requests** cover time, profiles, activity budgets, Together, websites, apps, internet access for an app, USB storage and help installing software. A child can explain a request, remind a parent, read replies, acknowledge messages and save a wish list. Parents can grant temporary or permanent access, end a timer early and review previous decisions. The PC can submit a time request at cutoff. Time, profile, activity and Together requests close at local midnight. Other requests stay open. An adult still chooses and runs any installer.
- **Websites** use per-child Chrome and Edge URL policies. Chrome Incognito and Guest have separate switches. The optional [Chrome extension](docs/chrome.md) adds requests, site time, reporting status and configurable domain or detailed URL and page-title history. Website budgets depend on active Chrome reports. With enforcement on, the extension can stop already-open Chrome tabs when a site or its activity category runs out of time. The child can request extra time from that screen.
- **Programs** have foreground limits and a local inventory. Both parent dashboards show detected installs, updates and removals separately for the computer and the selected child. A phone can opt into program alerts. With separate administrator approval, a reviewed AppLocker template restricts launches and installers, and Windows Filtering Platform limits internet to approved executable paths. Removable storage has its own control. Verify the real Windows results in both child and administrator accounts.
- **Protection status** separates saved intent, Windows policy writes, live reports and unavailable controls. Recovery can restart the visible companion, return a child to sign-in if that companion stays offline, or suspend Chrome connections if required reporting fails. Time-limited parent exceptions are available.
- **Live View** shares the selected display of an enrolled child with visible status and a Stop control. The default local sharing choice lasts until stop, lock or a user switch. A parent can require a local invitation on each visit or disable sharing. No recording, audio capture, remote input or administrator screen sharing.
- **Continuity** includes automatic Windows services, an optional signed updater with a quiet window and rollback, local certificate renewal and verified encrypted snapshots. Before accepting an update the supervisor checks the new worker’s reports for enabled protections. Status checks cover power, the SSH listener, Tailscale and Codex startup. Dated remote checks prompt the administrator to retest access. Those administration tools are managed separately.

## Where the data goes

**Usage history stays on the PC indefinitely.** The active database has no age-based purge. Snapshot rotation affects backup copies only. Optional detailed Chrome history filters known sensitive fields. Addresses and titles can still contain private information. Children see which activity is recorded. Optional hardware status counts devices without opening a camera or identifying people.

Each phone uses trusted local HTTPS and a single-use code for its parent. The Home Screen app caches public interface files only. It needs the PC for current activity, controls and Live View. Opt-in [Web Push alerts](docs/windows.md#opt-in-to-phone-alerts) use the browser push service and outbound internet. Detailed alerts can include a child’s name and domain or program. Full URLs, titles and screen content stay out of notifications.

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
