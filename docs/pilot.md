# Family PC pilot and recovery checklist

Keep a private copy of this checklist with the date, Windows build, Family PC version, extension version, account IDs and pass or fail evidence. Use fictional browsing and disposable files. Keep names, addresses, screenshots of real sessions, access keys and activity out of public issues. Read the [Windows guide](windows.md) before applying any changes.

**Keep the previous filter available until every relevant check passes on the actual machine.** The software does not remove another filter, enroll Chrome, set up remote administration, publish a release or sign in an administrator.

## 1. Check readiness before installing

- [ ] Verify the physical machine, Windows edition and updates. Review a local inventory and existing browser, firewall, storage and application policies. Confirm the standard child users are distinct and an adult can recover locally after a cold boot.
- [ ] For remote maintenance, separately confirm node identity, current authorization, expected tags and the approved one-way SSH policy. Use the full MagicDNS name from each authorized workstation. Confirm the shared machine has no reciprocal grant. Keep the phone dashboard on home Wi-Fi.
- [ ] Verify the admin-only support agent and its startup task independently. Check the owner, a restart before any interactive sign-in and a real attended support session. Verify the SSH listener belongs to the service. After a successful remote exercise, check the [dated confirmations](windows.md#confirm-remote-support), expiration and reset after a restart. Leave interactive administrator sign-in manual. Check AC sleep and hibernation in the actual power plan.
- [ ] Reserve a private IPv4 address and verify local name resolution from the phone. Keep 8443 private to the local interface and home subnet. Check available space on the history drive. Compare the package digest independently before extracting.
- [ ] Review the [portable rules](settings.md) privately. The enrolled SIDs, local executable catalog, certificates, push subscriptions, key rings, pairing records, release trust and database stay local. No PC-side Git sync is required. Explain exactly which features record activity.

## 2. Start in Preview

- [ ] After approval, follow [installation and pairing](windows.md#start-in-preview). Boot without a parent signed in. Check all three services and freshness from a phone on Wi-Fi without a VPN. Verify the certificate fingerprint in person. Do not bypass a trust warning.
- [ ] Pair from the installed Home Screen app with a one-use code. Verify a second use fails, the app opens standalone, offline retry works, and a revoked device cannot reconnect. Test an interface update with an open form and confirm unsaved input survives until the form closes.
- [ ] Enable alerts on a test phone. Confirm a test alert, a real request, the inbox link, quiet hours, privacy mode and revocation. Compare the original inbox while the phone is offline. Verify delivery resumes after worker restart. A provider receipt alone cannot confirm delivery.
- [ ] Sign into each child account. Verify the correct name, visible recording notice, tray, available access and separate requests. Try a duplicate, a reminder after 15 minutes and a parent reply. Verify the admin account has no child limits, activity reporting or Live View.
- [ ] With both people present, choose one display locally, test visible sharing, Stop, lock, user switching, disconnect, per-visit permission and Off. Verify another user’s screen never appears.
- [ ] Compare both parent dashboards. Check per-child options, PC options, split days, a closed date, next opening, time zone, local midnight and a conflicting simultaneous edit. Export and compare a rule file. Change it after review and check that stale approval cannot be applied.
- [ ] Review installed, observed and missing programs. Map exact executable paths locally. Audit AppLocker with a reviewed digest and inspect the event log for normal schoolwork and administrator tools. Plan again before authorizing the reviewed template. Keep network authorization off until the child has a reviewed list of working paths.

## 3. Verify each control in a supervised enforcement window

Use the [local enforcement switch](windows.md#verify-coverage-before-retiring-another-filter) with the administrator present. Record separately what was configured, what Windows accepted and what worked. Treat stale or unavailable results as unresolved.

| Area | Required behavior on each enrolled account |
| --- | --- |
| Time | Compare foreground input, active playback, idle time, lock and a switched user against a clock. Check warning, cutoff, one automatic time request and bonus from the phone. Check today’s totals after a reboot. |
| Requests | Exercise time, website, app, app internet, installation help and USB. Test decline with a reply, a timer, extension, explicit revocation, expiry, permanent approval where offered and turning off a request type. Installation help must never run a program or elevate the child. |
| Midnight | Leave time and website requests open overnight. Check the earlier time request closes with a single entry and cannot be approved the next day. The site request should stay pending. Verify a new time request, even after a restart. |
| Chrome | Check the [managed setup](chrome.md). Verify effective URL lists, Guest and Incognito. Test ordinary domains and subdomains, blocked visits, expiry, site limits and reload. Leave a limited site open with activity in one profile and an idle window in a second profile. Compare one minute against a clock. Verify cutoff on active and background tabs, a timed exception, return to the page and reblocking at expiry. Test a harmless URL and title, domain-only mode and reporting off. |
| Recovery | Close Chrome normally. Confirm no suspension. In a controlled missing-report test with Chrome open, check two-minute suspension and recovery on a valid report. Confirm the visible child dashboard retries startup and a missing required companion returns the child to sign-in. Verify short parent recovery timers expire. Confirm a failed return to sign-in appears in both dashboards and the event log, then check recovery. |
| Programs | Confirm ordinary adult-installed programs work offline. Test launch restriction, existing-window minimization and release. Verify a benign test installer, script, Store action and portable program are denied as intended. Repeat a permitted action under the separate administrator. |
| Software history | Check the first scan establishes a baseline. Compare a permitted test app change with the next scan, then check the version, scope, search and opt-in alert. Sign out, disable inventory, re-enable and confirm no invented removals. |
| Network | Verify allowed and denied executables, IPv4 and IPv6, temporary permission, previously open connections, network loss and restart. Include alternate browsers and networked helper apps. Verify the parent dashboard and administrator SSH still work. |
| Storage | Use a disposable removable drive. Try read and write, unplug and reconnect, grant 15 minutes, expire the grant and recheck after sign-in. Confirm administrator access and ordinary input devices still work. |
| History | Compare the same period, app totals, website durations, page search, requests and device health events on both parent interfaces. Disabled tracking must stop new measurements. Preserve older days. |

### Test family tools before depending on them

- [ ] Use two separate named parent pairings. Have both edit the same revision. Verify that one sees a conflict. Check history for the right parent and confirm revocation on Windows affects only the intended device.
- [ ] Give a child 10 minutes for Games, spend a minute, switch profiles, then return. Confirm the balance follows the child. Test a schedule boundary, a vacation ending and a manual choice expiring.
- [ ] Try a category with an app and a Chrome domain. Check the warning, an already open tab, the reason in Recent restrictions, a request with a note, a reminder and an approved category credit. Verify the ordinary allowance is unchanged.
- [ ] Allow removable storage in Everyday and block it in Homework. Check the current rule on both parent dashboards. Approve a timed request, end the timer and verify that Homework blocks the drive again. Return to Everyday and confirm normal access. During Together, verify that one participant's block still applies after a grant for another.
- [ ] Check cap reservations and overflow into shared extra time. Try both Together funding choices. Confirm the stricter opening hours and program rules take effect, Live View is off and a participant pause locks the host.
- [ ] Reach the daily limit with a normal desktop and an exempt app open. Expect sign-in unless Windows can prove the restricted offline workspace. Only test an independently reviewed restricted configuration on a disposable standard account. Confirm other programs, internet access and administrator protections separately.
- [ ] Check messages, mark-as-read status, wish list, user switching, the weekly summary and its opt-in alert. Disable each feature and confirm new collection and requests stop where applicable. Review and restore a single saved field without undoing a later unrelated edit.

## 4. Rehearse continuity on a disposable PC first

- [ ] Create and verify a protected snapshot. Add a fictional event, restore the earlier copy, then restore the safety copy. Verify exact totals and scope, including an unchanged pairing. Repeat with edited settings. Never rehearse destructive restores on the family database.
- [ ] Verify automatic service recovery after an unexpected failure, cold boot and lost Wi-Fi. Confirm a deliberate service stop remains stopped. Test before Windows user sign-in and while a child is active.
- [ ] On a test channel, verify deferral during use, activation only after quiet time, unchanged history, active companion update, rollback on a failed health check and recovery after interrupted activation. Verify a held version is skipped. Exercise certificate renewal under existing trust and replacement of external certificates separately.
- [ ] In a disposable test update, verify the new worker reports the expected release, process, revision and protection status. An unconfirmed network or launch policy must prevent acceptance. Check paired-phone preferences and retry state across an update and compatible rollback.
- [ ] Run an actual 24-hour observation on the expected hardware. Track private memory, CPU, handle counts, GDI objects, free space, worker freshness, alerts, meter accuracy and database growth. Accelerated synthetic days cover time logic only.
- [ ] Repeat the administrator and child tests after reboot. Keep any previous filter until all intended clients are covered. If results are ambiguous, return to preview and record the unresolved control.

## Recovery from the unrestricted local administrator

1. Switch to Preview with `.\Set-Mode.ps1 -Computer $env:COMPUTERNAME -Mode Preview`. Check local sign-in, service health and worker freshness. A switch to Preview alone does not clear every independent Windows policy.
2. With child profiles loaded, review `.\Restore-Browsers.ps1 -Computer $env:COMPUTERNAME -WhatIf`. Omit `-WhatIf` to release owned values after review. Check effective Chrome and Edge rules. Remove the extension registration separately if retiring it.
3. In **Local Windows setup**, turn off network authorization and check the result. If the worker cannot clear the filters, use the installed administrator CLI below. It removes the Family PC sublayer and clears local authorization.
4. To remove an audited or enforced launch policy use `.\Application-Control.ps1 -Computer $env:COMPUTERNAME -Action Restore` from the matching release. Stop and reconcile independent edits if it detects drift. Confirm the original policy, storage settings and admin access.
5. For a release or history fault, follow the [update and backup procedures](windows.md#recovery-and-updates). Keep keys, the original database, safety copy and recovery journals intact. Recheck both child and administrator capabilities before resuming.

```powershell
$root = Join-Path $env:ProgramData 'FamilyPC'
$release = (Get-Content "$root\current.txt" -Raw).Trim()
& "$release\FamilyPC.exe" restore-internet $env:COMPUTERNAME
```
