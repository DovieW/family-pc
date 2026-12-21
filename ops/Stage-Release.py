#!/usr/bin/env python3
"""Stage a fresh unsigned Windows package from a restored checkout. Never install or publish."""
from hashlib import file_digest
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[1]
ARTIFACTS = ROOT / "artifacts"


def dotnet(*args):
    result = subprocess.run(["dotnet", *args], cwd=ROOT, text=True, stdout=subprocess.PIPE,
                            stderr=subprocess.STDOUT, timeout=600)
    if result.returncode:
        raise SystemExit(result.stdout)
    return result.stdout


def main():
    ARTIFACTS.mkdir(exist_ok=True)
    dotnet("build", "-c", "Release", "--no-restore")
    tests = dotnet("run", "--project", "tests/Checks", "-c", "Release", "--no-build")
    stage = Path(tempfile.mkdtemp(prefix="candidate-", dir=ARTIFACTS))
    try:
        with tempfile.TemporaryDirectory(prefix="package-", dir=stage) as folder:
            package = Path(folder)
            for project in ["FamilyPC", "FamilyCompanion"]:
                dotnet("publish", "src/" + project, "--no-restore", "-c", "Release", "-r", "win-x64",
                       "--self-contained", "-p:DebugType=None", "-o", package / "app")
            for path in (ROOT / "ops").glob("*.ps1"):
                if path.name != "Build.ps1":
                    shutil.copy(path, package / path.name)
            for doc in ["chrome.md", "settings.md", "windows.md", "pilot.md", "family.md"]:
                shutil.copy(ROOT / "docs" / doc, package / doc)
            archive = stage / "FamilyPC-win-x64.zip"
            with ZipFile(archive, "x", compression=ZIP_DEFLATED) as output:
                for path in sorted(package.rglob("*")):
                    if path.is_symlink():
                        raise ValueError("Package cannot contain links.")
                    if path.is_file():
                        output.write(path, path.relative_to(package).as_posix())
            with archive.open("rb") as payload:
                digest = file_digest(payload, "sha256").hexdigest().upper()
            archive.with_suffix(".zip.sha256").write_text(digest + "  " + archive.name + "\n", encoding="ascii")
            result = json.loads(dotnet("tests/Checks/bin/Release/net10.0/Checks.dll", "check-package", archive))
            if digest != result["sha256"]:
                raise ValueError("Packaging and inspection disagree.")
        print(json.dumps(dict(archive=str(archive), checks=tests.strip().splitlines()[-1],
                              signed=False, published=False, **result)))
    except BaseException:
        shutil.rmtree(stage)
        raise


if __name__ == "__main__":
    main()
