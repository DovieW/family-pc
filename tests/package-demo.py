"""Test the actual self-contained Windows ZIP in a temporary, fictional showcase."""
from hashlib import file_digest, sha256
from http.client import HTTPConnection
from pathlib import Path
from tempfile import TemporaryDirectory
from time import monotonic
from zipfile import ZipFile
import json
import os
import re
import socket
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
if sys.platform != "win32":
    raise SystemExit("Use the isolated Windows desktop job.")


def require(condition, description):
    if not condition:
        raise RuntimeError(description)


# Always build from the restored checkout. Never accept a user-supplied executable.
staged = subprocess.run([sys.executable, "-B", "ops/Stage-Release.py"], cwd=root, text=True,
                        stdout=subprocess.PIPE, timeout=420, check=True)
candidate = json.loads(staged.stdout)
require(candidate["signed"] is False and candidate["published"] is False and candidate["testSignatureVerified"],
        "Expected an unsigned and unpublished test package.")
archive = Path(candidate["archive"]).resolve(strict=True)
require(archive.is_relative_to(root / "artifacts"), "Expected a local test archive.")
with archive.open("rb") as data:
    require(file_digest(data, "sha256").hexdigest() == candidate["sha256"].lower(), "Test package changed.")

with TemporaryDirectory(prefix="family-showcase-") as scratch:
    folder = Path(scratch)
    package = folder / "release"
    with ZipFile(archive) as build:
        build.extractall(package)
    for file in ["family.md", "app/FamilyPC.exe", "app/FamilyCompanion.exe", "app/e_sqlite3.dll", "app/coreclr.dll",
                 "Application-Control.ps1", "Policy.ps1", "pilot.md"]:
        require((package / file).is_file(), "Missing " + file)
    with socket.socket() as free:
        free.bind(("127.0.0.1", 0))
        port = free.getsockname()[1]
    origin = f"http://127.0.0.1:{port}"
    env = dict(os.environ, TMP=scratch, TEMP=scratch)
    process = subprocess.Popen([str(package / "app/FamilyPC.exe"), "showcase", str(port)], env=env, cwd=folder)
    client = HTTPConnection("127.0.0.1", port, timeout=6)

    def read(path, body=None):
        headers = {"X-Family-PC": "1", "Origin": origin, "Content-Type": "application/json"}
        client.request("GET" if body is None else "POST", path, None if body is None else json.dumps(body), headers)
        response = client.getresponse()
        data = response.read()
        require(response.status == 200, f"{path} returned {response.status}")
        require("no-store" in response.getheader("Cache-Control", ""), f"Unexpected cache mode on {path}")
        return json.loads(data) if path.startswith("/api/") else data

    try:
        until = monotonic() + 35
        while True:
            try:
                home = read("/api/home")
                break
            except ConnectionRefusedError:
                client.close()
                if process.poll() is not None or monotonic() > until:
                    raise
                try:
                    process.wait(timeout=.2)
                except subprocess.TimeoutExpired:
                    pass
        require(home["demo"] is True and home["enforce"] is False, "Expected the fictional showcase.")
        require([p["id"] for p in home["children"]] == ["mia", "noah"], "Wrong demo roster.")
        worker = read("/sw.js").decode("utf-8")
        shell = json.loads(re.search(r"const assets = (\{[^\n]+\});", worker).group(1))
        require({"/", "/pwa.js", "/reports.js", "/alerts.js", "/live.js"}.issubset(shell), "Incomplete shell.")
        for path, digest in shell.items():
            require(path.startswith("/") and not path.startswith("/api/"), "Non-shell resource.")
            require(sha256(read(path)).hexdigest() == digest, "Wrong asset bytes for " + path)
        changes = read("/api/events/mia?programs=true")["items"]
        shared = next(item for item in changes if item["child"] == "" and item["event"] == "updated")
        require(read(f"/api/program-notice/{shared['id']}") == shared, "Cannot reopen the software event.")
        digest = next(item for item in read("/api/events/noah")["items"] if item["event"] == "digest")
        week = read(f"/api/weekly-notice/{digest['id']}")
        require(week["child"] == "noah", "Wrong household digest.")
        require("Games" in read("/api/restrictions/mia")["items"][0]["note"], "Missing reason for a restriction.")
        decision = read("/api/simulate/mia", {"date": home["local"][:10], "time": "15:00",
                                              "app": "blocks", "profile": "study"})
        require(not decision["view"]["allowed"] and decision["view"]["profile"] == "Homework",
                "The packaged profile preview did not apply the games limit.")
        revision = home["revision"]
        paused = read("/api/children/mia", {"revision": revision, "action": "pause", "paused": True})
        require(paused["children"][0]["paused"] and read("/api/home")["revision"] == revision + 1,
                "A fictional parent edit did not survive a refresh.")
        switched = read("/api/children/mia", {"revision": revision + 1, "action": "activate",
                                              "minutes": 30, "key": "free"})
        require(switched["children"][0]["time"]["profile"] == "Free time" and
                switched["children"][0]["decision"]["reason"] == "paused",
                "A temporary profile must not override the parent's pause.")
        print(json.dumps(dict(version=candidate["version"], assets=len(shell), softwareEvents=len(changes),
                              passed=True, mode="loopback showcase", installed=False)))
    finally:
        client.close()
        if process.poll() is None:
            process.terminate()
        process.wait(timeout=10)
