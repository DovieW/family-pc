# Family tools

A child signs into their own standard Windows account. Everyday is the ordinary rule set for that account. A profile can change a few rules for part of a day. A parent can see what applies right now, what comes next, what was blocked, and how much time is left.

## Start with one child

1. On the phone, choose the child and open **Rules → Family tools → Family features**. On Windows, choose the child and open **Family tools → Features**. Enable the tools you want. The switches start off. A disabled feature keeps its definitions and previously recorded history.
2. In **Activity budgets** on the phone or **Budgets** on Windows, create Games. Give it 45 minutes, add game program names without `.exe` and enter domains without paths. Create Schoolwork if you want a different allowance for reading or writing.
3. Create Homework in **Profiles**. Set the Games limit to 0 and leave the other fields on Everyday. A blank limit inherits the category default. A saved list replaces the corresponding Everyday list. An explicitly empty list clears it.
4. Use **Test before saving** on the phone or **Test draft** on Windows. Select the PC date and time, then try a game, a school site or a program's internet access. Optional usage fields replace that day's totals in the preview. Saving the profile makes it available for assignment.
5. Schedule Homework for the desired weekdays. Create a vacation assignment for dates that should use different rules. For a single exception, activate a profile for a chosen duration or approve a child's request. The schedule resumes automatically.
6. Keep enforcement off during review. With a separate recovery administrator available, follow the [pilot checklist](pilot.md) before relying on the rules.

## How time works

**Profiles.** A temporary choice takes priority over vacation dates, then weekly assignments, then Everyday. A date range includes its last day. A time range includes the start and ends just before the stated end. Split an overnight assignment at midnight. Two assignments with the same priority cannot overlap. A vacation can cover multiple children, each using their own profile with the chosen name. All times follow the PC clock and its configured time zone. When a local hour repeats, the same schedule applies both times. The countdown accounts for a skipped or repeated hour.

**Categories.** Time in a category follows its ID all day. Playing for 20 minutes under a 45-minute Games limit leaves 25 minutes. Homework can temporarily block Games, and the 25 minutes return when the original limit applies again. An activity top-up increases that category's finite allowance today. It never adds regular minutes, opens a closed schedule or lifts separate program and website restrictions. Use −1 for unlimited, 0 to block, or 1–1,440 minutes. Keep IDs stable when renaming or moving categories.

**Assignments.** The most specific matching Chrome domain wins, then the program, then the optional `other` category. Every program or exact domain can have only one assignment. A domain includes its subdomains. A different category can claim a more specific subdomain. The `other` category takes no explicit assignments and cannot be exempt. Chrome website budgets require recording, managed website controls and a current [Chrome reporter](chrome.md). Other browsers do not contribute per-site time. Program cutoffs depend on program limits and the actual Windows protections in place.

**Exemptions.** An eligible exempt activity still appears in usage totals and spends its own category time. It consumes no regular time. A website exemption needs a recorded, explicitly assigned Chrome domain. Classifying an entire browser as schoolwork cannot make all browsing exempt. For a desktop exemption, name the individual program.

**At zero regular minutes**, an ordinary desktop goes back to Windows sign-in. The worker can continue an already active offline program only on a verified restricted desktop. It requires active measurement, program limits, required companion reporting, Windows application control, an empty program internet allowlist with applied network protections, a fresh connected companion, no open Chrome session and no Together session. It checks the effective enforced AppLocker rules for that child, the reviewed executable paths and the processes in the signed-in session. Only exact offline exceptions and limited Windows support processes qualify. Unknown or stale evidence, other programs, a pause, a closed schedule or the activity's own cutoff prevent the exception. This check reads existing protections. It does not create a restricted desktop. A normal installer-blocking policy is insufficient. The simulator assumes a lock because it cannot establish this proof.

**Warnings.** The existing warning switch and lead time apply to impending limits, closing hours and profile changes. The worker checks about every five seconds. Warnings can rearm after a top-up. There is no extra grace time, banking or automatic reward.

**Temporary access.** A timed USB approval can open storage during Homework even when Everyday already allows it. Ending the timer restores the rule for the active profile. A permanent approval edits Everyday and leaves explicit profile overrides in place. The storage control shows the active rule and lets you edit Everyday separately. During Together, every participant must have permission. A timer for the host alone cannot lift another child's restriction. Check the Windows protection report before relying on a device change.

## Use the PC together

Create a group under **Shared screen time** or **Shared time** and enable the matching switch for each child. One child can belong to one enabled cap or extra group and one enabled Together group.

| Mode | Who spends time |
| --- | --- |
| Shared cap | Regular time also spends the group balance. A child's reservation is used first. Everyone can then use unreserved time. Both the personal limit and group balance apply. |
| Shared extra minutes | Each child spends personal time first. Only overflow uses the group balance. A later personal top-up stays available in full. A child without a daily limit does not draw on this pool. |
| Together | A child chooses siblings in **My day → Together** or a parent starts a session. The approving parent chooses to spend the joint allowance once, or each participant's own applicable time. The physical activity is recorded once. Individual category, app and site limits still apply. |

Only cap groups support reservations. A membership edit releases unused reservations without refunding time already spent that day. Keep the group ID stable. In Together, a joint allowance can fund a session after personal minutes run out. The personal option still respects individual exemptions, caps and extra pools.

The live session shows the participants, how the time is being paid for and the current countdown. For example, two children using personal time with ten flexible minutes in a shared cap have five minutes together if both are spending regular time. Reservations, different personal balances and individual exemptions can change that estimate. The weekly digest distinguishes time spent hosting from time spent joining a sibling. Only the host records the physical screen time.

The signed-in account hosts the session. Everyone must have activity enabled. A guest's website budget requires website history on the host. Family PC combines everyone's access restrictions, including opening hours, program blocks, website rules, USB storage, internet lists and the earliest idle lock. It keeps the host's recording preferences and turns off Live View. The group ends when the host locks or switches accounts. If a participant is paused, their hours close, the selected time runs out or the approved duration ends, the enforcing worker requests a lock before returning to ordinary access. An adult can explicitly end the session. Only one Together session can run at once.

## Requests, messages and parents

The child's **My time** window shows current access, time remaining, pending requests, replies and reminders. **My day** adds category balances, the upcoming profile, Together, messages and a wish list. **Switch user** locks the workstation and keeps open work. Chrome offers website, time, profile and activity requests when enabled.

A child can include a short reason with a request and remind a parent after 15 minutes. Time, profile, category and Together requests close at the end of the local day. An approval follows its own time limit. Category credits expire at midnight. Together sessions are capped at midnight. A wish is a saved idea, separate from the approval queue. A parent can send a message of up to 400 characters and see when the child marks it read.

Use **PC health → Parents & phones** in the Windows administrator dashboard to add a parent, issue a one-use code for that parent or assign an existing phone. Both parents have the same family controls. Only the Windows administrator can create or remove identities, pair devices and remove someone else's access. A phone can sign itself out. Concurrent changes use a revision number. After a conflict, reload and review the newer settings before saving.

## Understand decisions and history

- **Recent restrictions** shows the reason recorded for a blocked app or reported Chrome page. It works without the optional detailed activity timeline. **Check current rule** opens the simulator with the activity filled in. Current rules may have changed since the event.
- **Rule simulator** uses today's active permissions and the selected day's totals, unless you supply other values. For a different date, it excludes temporary permissions and sessions. It evaluates the policy, including program internet allowlists and USB storage. It cannot confirm Windows deployment or predict a site's independent response. It never updates usage or saves the draft.
- **Activity timeline** lets a parent browse recorded intervals and events. Turn on activity recording as well as the timeline to save new intervals. Previously recorded totals cannot recreate missing intervals.
- **Weekly digest** compares the chosen seven days with the previous week. It shows busy hours, frequently used apps and sites, new activity, requests and blocks. Optional weekly phone alerts open the last completed Monday through Sunday after the phone is authenticated. Enable them separately under **Devices → Phone alerts**.
- **Change history** records the actor and revision. With configuration restore enabled, select a saved revision, compare the previous settings with today's values, then choose fields to restore. Lists such as profile definitions are reviewed as a unit. Restore creates another revision. Activity, replies, personal bonuses, temporary access and pairing records are outside the settings snapshot.

The household database stays on the PC and history has no automatic deletion deadline. A phone displays current results over the local connection. The optional push service is separate. See [pairing and notification details](windows.md#pair-the-phone).

## Keep the configuration in a private repository

Export schema 3 from the Windows dashboard and preserve the `computer` and `profiles` objects as described in the [settings reference](settings.md#save-rules-in-a-private-repository). The top-level `profiles` object contains Everyday rules by enrolled ID. The `family` object holds the named profiles, assignments, categories, groups and switches. The content below is a fictional replacement for `family` on a PC with one enrolled ID, `child-1`.

```json
{
  "children": {
    "child-1": {
      "features": {
        "profiles": true, "schedule": true, "vacation": true,
        "budgets": true, "exemptions": true, "shared": false, "together": false,
        "messages": true, "wishlist": true, "switchUser": true,
        "timeline": false, "digest": false, "askProfile": true,
        "askCategory": true, "askTogether": false, "explanations": true,
        "simulator": true, "reasons": true
      },
      "profiles": [
        {"id": "study", "name": "Homework", "webMode": "approved", "limits": {"games": 0}},
        {"id": "free", "name": "Free time", "limits": {"games": 45}},
        {"id": "trip", "name": "Vacation", "minutes": 150,
          "windows": [{"start": "09:00", "end": "20:00"}]}
      ],
      "schedule": [
        {"profile": "study", "weekday": "Monday", "start": "14:00", "end": "16:00"},
        {"profile": "free", "weekday": "Monday", "start": "16:00", "end": "18:00"},
        {"profile": "trip", "from": "2027-02-12", "to": "2027-02-16", "start": "00:00", "end": "24:00"}
      ],
      "categories": [
        {"id": "writing", "name": "Writing", "minutes": -1, "apps": ["winword"], "sites": [], "exempt": true},
        {"id": "games", "name": "Games", "minutes": 45, "apps": ["blocks"], "sites": ["games.example"], "exempt": false}
      ]
    }
  },
  "pools": [],
  "undo": true
}
```

With a second enrolled child, use both real IDs under `family.children`. Enable `shared`, `together` and optionally `askTogether` for each participant. This example replaces the `pools` array. To use a pool of extra minutes instead of the cap, choose `extra` and set all member reservations to zero.

```json
[
  {"id": "afternoon", "name": "Family time", "mode": "cap", "minutes": 180,
    "members": {"child-1": 45, "child-2": 45}, "enabled": true},
  {"id": "movie", "name": "Movie night", "mode": "together", "minutes": 90,
    "members": {"child-1": 0, "child-2": 0}, "enabled": true}
]
```

IDs are 1–48 lowercase letters, digits, underscores or hyphens, beginning with a letter or digit. Give each profile and category a unique name of up to 40 characters. `everyday` is reserved. Profile overrides can include `minutes`, `windows`, `webMode`, `sites`, `blockedSites`, `apps`, `internetApps`, `siteLimits`, `blockStorage`, `requests`, `requestKinds` and `limits`. Leave an override out or set it to `null` for inheritance. A sparse `limits` map changes just the named category IDs. Use `requestKinds` to narrow available requests to a subset of `time`, `site`, `app`, `internet`, `install`, `usb`, `profile`, `category` and `together`. Each request type still needs its individual switch.

## Feature reference

All 18 switches below live under each child's `features`. Include all 18 when importing settings. The household switch `family.undo` also defaults to `false`. The phone's per-device weekly reminder is a separate opt-in. The PC does not fetch settings from Git or publish household data.

| Key | Default | Effect when enabled |
| --- | --- | --- |
| `profiles` | `false` | Apply named profiles, including temporary activations. |
| `schedule` | `false` | Apply weekly assignments when profiles are enabled. |
| `vacation` | `false` | Give date assignments priority over weekly ones when profiles are enabled. |
| `budgets` | `false` | Count per-category seconds when activity recording is on. |
| `exemptions` | `false` | Exclude eligible exempt activity from regular charges. Requires budgets. |
| `shared` | `false` | Use the child's enabled cap or extra group with activity recording. |
| `together` | `false` | Participate in an approved session with an enabled group and activity recording. |
| `messages` | `false` | Exchange parent notes and read acknowledgements. |
| `wishlist` | `false` | Let the child save up to 50 active ideas and remove them. |
| `switchUser` | `false` | Show the child a shortcut to Windows sign-in. |
| `timeline` | `false` | Save additional activity intervals and profile changes. |
| `digest` | `false` | Show the weekly report and make weekly reminders eligible. |
| `askProfile` | `false` | Let the child request a named profile. |
| `askCategory` | `false` | Let the child request extra minutes for a timed category. |
| `askTogether` | `false` | Let the child choose eligible siblings for parent approval. |
| `explanations` | `false` | Allow a short optional reason of up to 200 characters with a request. |
| `simulator` | `false` | Preview proposed or saved rules without changing the PC. |
| `reasons` | `false` | Explain current restrictions and record reasons for newly observed app and site blocks. |
