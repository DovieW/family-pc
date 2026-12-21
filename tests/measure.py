"""Read-only timing and resource checks against a local synthetic demo on Linux."""
from http.client import HTTPConnection
from pathlib import Path
import json
import statistics
import sys
import time

proc = Path("/proc") / str(int(sys.argv[1]))
args = (proc / "cmdline").read_bytes().rstrip(b"\0").split(b"\0")
# Match the executable's actual port so memory and response data come from the same process.
port = int(args.pop()) if args[-1].isdigit() else 5077
if len(args) < 2 or args[-1] not in (b"demo", b"showcase") or args[-2].rsplit(b"/", 1)[-1] not in (b"FamilyPC", b"FamilyPC.dll"):
    raise SystemExit("Use the PID of a local Family PC demo or showcase.")
client = HTTPConnection("127.0.0.1", port, timeout=5)
headers = {"X-Family-PC": "1"}
for batch in range(6):
    elapsed = []
    for _ in range(1000):
        start = time.perf_counter()
        client.request("GET", "/api/home", headers=headers)
        response = client.getresponse()
        assert response.status == 200 and json.loads(response.read())["demo"] is True
        elapsed.append((time.perf_counter() - start) * 1000)
    memory = int((proc / "status").read_text().split("VmRSS:")[1].split()[0])
    print(json.dumps(dict(requests=1000*(batch+1),median_ms=round(statistics.median(elapsed),3),
                          p95_ms=round(sorted(elapsed)[949],3),rss_MiB=round(memory/1024,1),
                          descriptors=len(list((proc / "fd").iterdir())))), flush=True)
client.close()
