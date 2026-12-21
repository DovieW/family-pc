"""Package only named, synthetic screenshots as a portable static gallery."""
import argparse
from html import escape
from pathlib import Path
from shutil import copyfile
from xml.etree import ElementTree
from zipfile import ZipFile, ZIP_DEFLATED

HERE = Path(__file__).resolve().parent
PROJECT = HERE.parents[1]
SHOTS = PROJECT / "artifacts/screenshots"
CATEGORIES = {
    "phone": ("Parent on Wi-Fi", "Home Screen app", {
        "today": "Today and time remaining", "inbox": "Requests from the family",
        "inbox-reply": "Approve for 23 minutes", "request-archive": "Replies and reminders",
        "rules": "Child rules", "child-controls": "Time and activity settings",
        "calendar": "Weekly hours and dates", "split-day": "Two sessions in one day",
        "special-day": "Add a special date", "give-access": "Give access",
        "grant": "Outside normal hours", "revoke": "End an exception",
        "programs": "Installed and observed programs", "program-changes": "Software history", "program-notice": "Open a software alert", "program-detail": "Program and internet access",
        "site-limit": "Set a website limit", "history": "Today’s activity",
        "compare": "Compare two periods", "visits": "Website visits and blocks",
        "visit-search": "Find a page by title", "devices": "Paired devices and health",
        "alerts": "Alerts and quiet hours", "health-log": "Health history",
        "pc-controls": "PC preferences", "protection": "Protection status",
    }),
    "family": ("Parent on Wi-Fi", "Home Screen app", {
        "today": "Active profile and budgets", "hub": "Family tools", "features": "Family feature switches",
        "profiles": "Profiles and schedule", "profile": "Edit profile overrides", "simulator": "Test draft rules",
        "weekly": "Weekly profile assignment", "vacation": "Family vacation dates",
        "storage": "USB exceptions during Homework",
        "categories": "Activity budgets", "category": "Choose category activities",
        "pools": "Family time and reserves", "pool": "Edit a shared group", "together": "Start a Together session",
        "watching": "Who is using the screen", "watching-detail": "Time and charges while watching together",
        "messages": "Parent messages and wish list", "restrictions": "Reason for a block", "digest": "Weekly digest",
        "timeline": "Activity timeline", "history": "Parent change history", "restore": "Review settings before undo",
    }),
    "extras": ("Parent on Wi-Fi", "Home Screen app", {
        "pair": "Pair a phone", "retry": "Pairing code expired", "install": "Home Screen guide",
        "extra": "Give more time", "pause": "Pause computer time", "hours": "Default hours",
        "storage": "USB storage", "sharing": "Live View choices",
        "add-site": "Approve a domain", "block-site": "Block a domain",
        "live": "Live View", "landscape": "Wide display", "zoom": "Read small text",
        "live-actions": "Change access during a visit", "notice": "Protection alert",
        "review-health": "Act on a status warning", "phones": "Manage phones",
        "revoke-phone": "Remove phone access", "dark": "Dark appearance",
    }),
    "admin": ("Administrator", "Windows", {
        "admin-today": "Family overview", "admin-requests": "Family inbox", "reply": "A timed approval and reply",
        "desk-0": "Per-child profiles", "editor-profile": "Edit a profile",
        "desk-1": "Scheduled and vacation profiles", "editor-week": "Weekly assignment",
        "editor-vacation": "Vacation dates", "desk-2": "Budget balances", "editor-category": "Activity membership",
        "desk-3": "Shared screen time", "editor-pool": "Daily cap and reservations", "editor-joint": "Start Together",
        "reply-together": "Choose who spends time", "desk-4": "Recent restrictions", "editor-simulation": "Rule simulator",
        "desk-5": "Messages and saved ideas", "desk-6": "Weekly digest", "desk-7": "Session timeline",
        "desk-8": "Review changes", "editor-restore": "Restore selected settings",
        "desk-9": "Parent identity and device management", "desk-10": "Feature switches",
        "admin-websites": "Website approvals and limits", "admin-apps": "App limits and internet",
        "admin-history": "Activity by day", "admin-programs": "Installed programs",
        "admin-health": "PC health checks", "child-options": "Child controls", "pc-options": "Computer preferences",
        "weekly-hours": "Split hours and exceptions", "hours": "Weekday and weekend hours",
        "grant": "Give temporary access", "current-access": "Review active timers",
        "profile-storage": "USB access during a profile and Together",
        "protection": "Windows and browser status", "sharing": "Screen sharing preferences",
        "recovery": "Temporary recovery exception", "policy-review": "Review a settings file",
        "local-programs": "Review executable paths", "launch-review": "Local application policy",
        "report-compare": "Compare activity", "report-visits": "Page title and URL",
        "report-replies": "Request archive", "report-events": "Permission events",
        "report-pc-events": "PC health events", "report-program-changes": "Program changes", "admin-compact": "Compact dashboard",
        "child-options-small": "Compact child options", "pc-options-small": "Compact PC options",
        "parent": "Alternate sample household",
    }),
    "child": ("My time", "Windows", {
        "child-family": "Current profile and switch user", "my-day-0": "My budgets and next profile",
        "my-day-1": "Ask to watch together", "my-day-active": "Watching together", "my-day-2": "Read a parent message", "my-day-3": "My wish list",
        "my-time": "Access and remaining time", "pending-time": "Check an existing request",
        "ask-internet": "Ask for internet access", "my-requests": "Replies and reminders",
        "my-history": "Earlier requests", "child": "With website history off",
        "prompt": "Per-visit screen sharing",
    }),
    "chrome": ("Chrome", "Browser", {
        "family": "Ask to switch profiles or add time", "category-limit": "Ask for more category time",
        "ask": "Ask about this site", "sent": "Request sent", "approved": "Already approved",
        "blocked": "A blocked site", "replies": "Check answers", "remind": "Reminder cooldown",
        "manual": "Enter a site", "empty": "Empty inbox", "disabled": "Requests off",
        "restricted-actions": "Some requests off", "offline": "Connection help", "dark": "Dark appearance",
        "limit": "Website time is up", "limit-pending": "More time requested",
    }),
}


def build(windows, output):
    roots = dict(phone=SHOTS / "v2-wk", extras=SHOTS / "extras", family=SHOTS / "family", admin=windows, child=windows,
                 chrome=PROJECT / "artifacts/extension")
    files = []
    groups = {}
    markup = []
    pages = {}
    for key, (group, platform, names) in CATEGORIES.items():
        group_id = "phone" if key in ("extras", "family") else key
        groups[group_id] = group
        for image, label in names.items():
            src = roots[key] / (("webkit-" if key == "family" else "") + image + ".png")
            if not src.is_file() or src.is_symlink() or src.read_bytes()[:8] != b"\x89PNG\r\n\x1a\n":
                raise ValueError(f"Expected synthetic PNG {src}")
            dest = f"screens/{key}-{image}.png"
            files.append((src, dest))
            size = "wide" if key in ("admin", "child") or image in ("landscape", "zoom") else "portrait"
            pages.setdefault(group_id, []).append((label, dest, size))
            markup.append(f'<a href="{dest}" data-group="{group_id}" data-label="{escape(label)}" '
                          f'class="shot {size}"><div><img loading="lazy" alt="{escape(label)}" src="{dest}"></div>'
                          f'<small>{group} · {platform}</small><strong>{escape(label)}</strong></a>')
    buttons = [f'<button type="button" data-filter="{k}">{v}</button>' for k, v in groups.items()]
    template = (HERE / "index.html").read_text(encoding="utf-8")
    page = template.replace("<!--grid-->", "\n".join(markup)).replace("<!--filters-->", "\n".join(buttons))
    version = ElementTree.parse(PROJECT / "Directory.Build.props").findtext("./PropertyGroup/Version")
    if not version:
        raise ValueError("The gallery needs a project version")
    page = page.replace("<!--count-->", str(len(files))).replace("<!--version-->", escape(version))
    (output / "screens").mkdir(parents=True, exist_ok=True)
    (output / "index.html").write_text(page, encoding="utf-8")
    for name in ["gallery.js", "gallery.css"]:
        files.append((HERE / name, name))
    for name in ["hill.svg", "icon.svg"]:
        files.append((PROJECT / "src/FamilyPC/wwwroot" / name, name))
    with ZipFile(output / "Family-PC-screens.zip", "w", compression=ZIP_DEFLATED) as bundle:
        bundle.write(output / "index.html", "index.html")
        for source, relative in files:
            copyfile(source, output / relative)
            bundle.write(output / relative, relative)
    # Include browsable pages for people opening the screenshots directly in GitHub.
    overview = [f"# Family PC {version} in pictures", "",
                f"Browse {len(markup)} screens from a fictional household. Choose a section below to open the full-size pictures.",
                "", "For the searchable offline gallery, choose **Code → Download ZIP** for this branch. Unzip it and open **index.html**. No setup or sign-in is needed.", "",
                "The phone views use WebKit. The Windows views come from the native app. All names, requests, activity and displayed content are examples.", ""]
    for key, items in pages.items():
        guide = [f"# {groups[key]}", "", "[All interfaces](README.md)", ""]
        overview.extend([f"## [{groups[key]} · {len(items)} screens]({key}.md)", ""])
        sample = {"phone": ("family-today", "family-profiles", "family-digest"),
                  "admin": ("admin-desk-3", "admin-editor-profile"),
                  "child": ("child-child-family", "child-my-day-0"),
                  "chrome": ("chrome-family", "chrome-category-limit")}[key]
        overview.extend(['<p>', *[f'  <a href="{key}.md"><img src="screens/{name}.png" width="{92 // len(sample)}%" alt="{groups[key]} preview"></a>'
                                  for name in sample], '</p>', ''])
        for label, dest, size in items:
            guide.extend([f"## {label}", "", f'<a href="{dest}"><img src="{dest}" alt="{escape(label)}" width="{900 if size=="wide" else 375}"></a>', ""])
        (output / (key + ".md")).write_text("\n".join(guide), encoding="utf-8")
    (output / "README.md").write_text("\n".join(overview), encoding="utf-8")
    print(f"Prepared {len(markup)} screens in {output}")


if __name__ == "__main__":
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("windows", type=Path, help="Extracted synthetic-views artifact")
    args.add_argument("--out", type=Path, default=SHOTS / "gallery")
    options = args.parse_args()
    build(options.windows, options.out)
