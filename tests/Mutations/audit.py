"""Independently reproduce the ledger from local Git history and cached dependencies."""
import io
import json
import re
import subprocess
import tempfile
import zipfile
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, timeout=60)


def extract(root, revision, *paths):
    data = git("archive", "--format=zip", revision, "--", *paths)
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        archive.extractall(root)


def reproduce(test_revision, source_revision, expected):
    # Use exactly the same tests against both revisions. No checkout, credentials,
    # real data, external packages, installed services or remote connections.
    with tempfile.TemporaryDirectory(prefix="family-pc-audit-") as folder:
        root = Path(folder)
        extract(root, test_revision, "tests/Checks")
        extract(root, source_revision, "src/FamilyCore", "src/FamilyPC", "Directory.Build.props")
        empty = root / "empty"
        empty.mkdir()
        project = "tests/Checks"
        for command in [
            ["restore", project, "--locked-mode", "--source", str(empty), "-p:NuGetAudit=false"],
            ["build", project, "--no-restore", "-c", "Release"],
        ]:
            result = subprocess.run(["dotnet", *command], cwd=root, timeout=180,
                                    capture_output=True, text=True)
            if result.returncode:
                raise RuntimeError(result.stdout + result.stderr)
        tests = subprocess.run(["dotnet", project + "/bin/Release/net10.0/Checks.dll", "--mutant"],
                               cwd=root, timeout=60, capture_output=True, text=True)
        if source_revision == test_revision:
            failures = set(re.findall(r"^(?:TEST FAILURE Exception )?(MT-\d+)  ", tests.stderr, re.M))
            if tests.returncode != 1 or not expected <= failures:
                raise RuntimeError("Missing original failure(s). " + tests.stderr)
        else:
            passes = set(re.findall(r"^PASS  (MT-\d+)  ", tests.stdout, re.M))
            if tests.returncode or not expected <= passes or not tests.stdout.rstrip().endswith("checks passed"):
                raise RuntimeError("Missing passing regression(s). " + tests.stderr)


def main():
    findings = json.loads((Path(__file__).parent / "findings.json").read_text(encoding="utf-8"))
    groups = defaultdict(set)
    seen = set()
    for item in findings:
        label, red, green = (item[field] for field in ("id", "red", "green"))
        if not re.fullmatch(r"MT-\d{3,}", label) or label in seen:
            raise ValueError("Expected unique finding IDs")
        if not all(re.fullmatch(r"[0-9a-f]{40}", sha) for sha in (red, green)) or red == green:
            raise ValueError("Expected distinct full commits")
        seen.add(label)
        groups[(red, green)].add(label)
    results = []
    for (red, green), ids in groups.items():
        git("merge-base", "--is-ancestor", red, green)
        git("merge-base", "--is-ancestor", green, "HEAD")
        # The test-only commit must not have changed the code it is testing.
        if git("diff", "--name-only", red + "^", red, "--", "src", "Directory.Build.props"):
            raise ValueError("The reproduction commit changed production code")
        reproduce(red, red, ids)
        reproduce(red, green, ids)
        results.append(dict(failedOn=red, passedOn=green, ids=sorted(ids)))
    print(json.dumps(dict(verifiedBugs=len(seen), evidence=results), indent=2))


if __name__ == "__main__":
    main()
