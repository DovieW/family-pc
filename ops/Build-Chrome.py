"""Create the isolated Chrome Web Store upload zip using Python 3.9+."""
from hashlib import sha256
import json
from pathlib import Path
import re
from zipfile import ZipFile, ZipInfo, ZIP_DEFLATED

root = Path(__file__).resolve().parents[1]
source = root / "extension"
out = root / "artifacts" / "extension"
out.mkdir(parents=True, exist_ok=True)
files = ("manifest.json", "domain.js", "activity.js", "reporter.js", "budget.js",
         "limit.js", "limit.html", "limit.css", "popup.js", "popup.css", "popup.html", "hill.svg",
         "icon16.png", "icon32.png", "icon48.png", "icon128.png")
data = {}
for name in files:
    path = source / name
    if not path.is_file() or path.is_symlink():
        raise ValueError(f"Missing or linked file {name}")
    data[name] = path.read_bytes()

manifest = json.loads(data["manifest.json"])
version = manifest["version"]
if (manifest["manifest_version"] != 3 or not re.fullmatch(r"[0-9]+(?:\.[0-9]+){2}", version)
        or manifest["permissions"] != ["nativeMessaging", "tabs", "webNavigation", "alarms"]
        or manifest["background"] != {"service_worker":"reporter.js","type":"module"}
        or manifest["incognito"] != "not_allowed"
        or manifest["action"]["default_popup"] != "popup.html"
        or "connect-src 'none'" not in manifest["content_security_policy"]["extension_pages"]
        or set(manifest) != {"manifest_version", "name", "version", "description", "icons",
                             "action", "permissions", "incognito", "background", "minimum_chrome_version", "content_security_policy"}):
    raise ValueError("Review the manifest and permissions before packaging.")

destination = out / f"family-pc-chrome-{version}.zip"
temp = destination.with_suffix(".tmp")
with ZipFile(temp, "w") as archive:
    for name, content in data.items():
        item = ZipInfo(name, (2026, 1, 1, 0, 0, 0))
        item.create_system = 3
        item.external_attr = 0o100644 << 16
        archive.writestr(item, content, compress_type=ZIP_DEFLATED, compresslevel=9)

with ZipFile(temp) as archive:
    if tuple(archive.namelist()) != files or any(archive.read(k) != v for k, v in data.items()):
        raise ValueError("Unexpected archive contents.")
temp.replace(destination)
digest = sha256(destination.read_bytes()).hexdigest()
destination.with_suffix(".zip.sha256").write_bytes(f"{digest}  {destination.name}\n".encode("ascii"))
print(json.dumps({"archive": str(destination), "sha256": digest, "bytes": destination.stat().st_size}))
