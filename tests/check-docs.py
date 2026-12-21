"""Exercise the published examples with the built executable and fictional data."""
from copy import deepcopy
import json
from pathlib import Path
import re
from subprocess import run
from tempfile import TemporaryDirectory

ROOT = Path(__file__).resolve().parents[1]
DOCS = ROOT / "docs"
APP = ROOT / "src/FamilyPC/bin/Release/net10.0/FamilyPC.dll"


def write(path, value):
    path.write_text(json.dumps(value), encoding="utf-8")


def snippets(text):
    return [json.loads(x) for x in re.findall(r"```json\n(.*?)\n```", text, re.DOTALL)]


def defaults(text, actual):
    pairs = re.findall(r"^\| `(\w+)` \| `([^`]+)` \|", text, re.MULTILINE)
    expected = {k: str(v).lower() for k, v in actual.items()}
    if len(pairs) != len(expected) or dict(pairs) != expected:
        raise ValueError(f"Settings reference differs from runtime: {set(pairs) ^ set(expected.items())}")
    return len(pairs)


def verify(temp):
    def invoke(action, *args):
        result = run(["dotnet", str(APP), action, str(temp), *[str(p) for p in args]],
                     capture_output=True, text=True, timeout=30)
        if result.returncode:
            raise ValueError(result.stderr or result.stdout or action)
        return json.loads(result.stdout)

    device, policy, checks = snippets((DOCS / "windows.md").read_text(encoding="utf-8"))
    if device["enforce"] or len(device["children"]) != 1:
        raise ValueError("The Windows example must start in Preview with a fictional profile.")
    (temp / "control").mkdir()
    write(temp / "device.json", device)
    write(temp / "control/policy.json", policy)
    write(temp / "checks.json", checks)
    invoke("validate")
    profile = device["children"][0]["id"]
    # Omitted options in the guide must resolve to the actual published defaults.
    policy.pop("computer", None)
    policy["rules"][profile].pop("options", None)
    write(temp / "control/policy.json", policy)
    export = temp / "example.json"
    invoke("export-settings", export)
    stored = json.loads(export.read_text(encoding="utf-8-sig"))
    guide = (DOCS / "settings.md").read_text(encoding="utf-8")
    first, second = guide.split("## Whole-computer policy")
    child = stored["profiles"][profile]
    fields = defaults(first, child["options"]) + defaults(second, stored["computer"])
    fragment, = snippets(guide)
    child.update(fragment)
    write(export, stored)
    diff = invoke("check-settings", export)
    if diff["changes"] < 4 or diff["revision"] != 1:
        raise ValueError("The example must produce a reviewable settings comparison.")
    if stored["schema"] != 3 or stored["family"] != {"children": {}, "pools": [], "undo": False}:
        raise ValueError("The legacy example must export a schema 3 plan with disabled family features.")
    tools = (DOCS / "family.md").read_text(encoding="utf-8")
    plan, pools = snippets(tools)
    policy["family"] = {"children": {profile: {"features": {}, "profiles": [], "categories": [], "schedule": []}},
                        "pools": [], "undo": False}
    write(temp / "control/policy.json", policy)
    blank = temp / "default-family.json"
    invoke("export-settings", blank)
    empty = json.loads(blank.read_text(encoding="utf-8-sig"))
    switches = empty["family"]["children"][profile]["features"]
    fields += defaults(tools, switches)
    stored["family"] = plan
    write(export, stored)
    invoke("check-settings", export)
    # Exercise the shared configuration against a disposable second account.
    other = "child-2"
    device["children"].append(dict(id=other, name="Sam", sid="S-1-5-21-1-2-3-1002"))
    policy["rules"][other] = deepcopy(policy["rules"][profile])
    stored["profiles"][other] = deepcopy(child)
    plan["children"][other] = deepcopy(plan["children"][profile])
    for value in plan["children"].values():
        value["features"].update(shared=True, together=True, askTogether=True)
    plan["pools"] = pools
    write(temp / "device.json", device)
    write(temp / "control/policy.json", policy)
    write(export, stored)
    if invoke("check-settings", export)["profiles"] != 2:
        raise ValueError("The two-child group example is incomplete.")
    return fields


def links():
    count = 0
    for source in [ROOT / "README.md", *DOCS.glob("*.md")]:
        for link in re.findall(r'(?:\]\(|src=")([^"\s)]+)', source.read_text(encoding="utf-8")):
            if "://" in link:
                continue
            path, _, anchor = link.partition("#")
            target = (source.parent / path).resolve() if path else source
            if not target.is_relative_to(ROOT) or not target.exists():
                raise ValueError(f"Missing link in {source.name}: {link}")
            if anchor:
                headings = re.findall(r"^#+ (.+)$", target.read_text(encoding="utf-8"), re.MULTILINE)
                if anchor not in {re.sub(r"[^\w -]", "", h.lower()).replace(" ", "-") for h in headings}:
                    raise ValueError(f"Missing heading in {source.name}: {link}")
            count += 1
    return count


if __name__ == "__main__":
    with TemporaryDirectory(prefix="family-pc-guide-") as folder:
        print(json.dumps(dict(settings=verify(Path(folder)), local_links=links(), examples="valid")))
