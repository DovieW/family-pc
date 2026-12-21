"""Stage a separate Cloudflare static-assets project. Never enroll Chrome or deploy."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from tempfile import TemporaryDirectory
import zipfile

root = Path(__file__).resolve().parents[1]


def identity(public_der):
    return "".join(chr(97 + int(h, 16)) for h in hashlib.sha256(public_der).hexdigest()[:32])


def update_xml(origin, extension_id, version):
    if not re.fullmatch(r"https://(?:[a-z0-9][a-z0-9-]*\.)+[a-z]{2,}", origin):
        raise ValueError("Use an HTTPS origin without a path or credentials.")
    if not re.fullmatch("[a-p]{32}", extension_id):
        raise ValueError("Check the extension ID.")
    if not re.fullmatch(r"\d+(?:\.\d+){2}", version) or any(int(i) > 65535 for i in version.split(".")):
        raise ValueError("Invalid Chrome version.")
    return ('<?xml version="1.0" encoding="UTF-8"?>\n'
            '<gupdate xmlns="http://www.google.com/update2/response" protocol="2.0">\n'
            f'  <app appid="{extension_id}">\n'
            f'    <updatecheck codebase="{origin}/family-pc/family-pc-{version}.crx" version="{version}"/>\n'
            '  </app>\n</gupdate>\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--origin", required=True)
    parser.add_argument("--id", required=True)
    parser.add_argument("--previous", help="Last published version or 'first' for initial staging")
    parser.add_argument("--key", type=Path, help="Dedicated external RSA PEM. Omit to preview the feed only.")
    parser.add_argument("--chrome", default="google-chrome")
    args = parser.parse_args()
    result = json.loads(subprocess.check_output([sys.executable, root / "ops/Build-Chrome.py"]))
    feed = args.origin + "/family-pc/updates.xml"
    with TemporaryDirectory(prefix="family-pc-stage-") as work:
        folder = Path(work) / "extension"
        with zipfile.ZipFile(result["archive"]) as archive:
            archive.extractall(folder)
        path = folder / "manifest.json"
        manifest = json.loads(path.read_text(encoding="utf-8"))
        version = manifest["version"]
        xml = update_xml(args.origin, args.id, version)
        if not args.key:
            print(json.dumps({"preview": True, "id": args.id, "url": feed, "xml": xml, "zip": result["sha256"]}))
            return
        if not args.previous:
            raise ValueError("Confirm the prior release version or use --previous first.")
        if args.previous != "first":
            update_xml(args.origin, args.id, args.previous)
            if tuple(map(int, version.split("."))) <= tuple(map(int, args.previous.split("."))):
                raise ValueError("Increase the extension version before staging.")
        key = args.key.resolve(strict=True)
        if (key.is_relative_to(root) or args.key.is_symlink() or not key.is_file()
                or (os.name == "posix" and key.stat().st_mode & 0o077)):
            raise ValueError("Use a private regular key file outside the checkout.")
        public = subprocess.check_output(["openssl", "pkey", "-in", key, "-pubout", "-outform", "DER"])
        if identity(public) != args.id:
            raise ValueError("Key does not match the reviewed extension ID.")
        manifest["update_url"] = feed
        path.write_text(json.dumps(manifest, ensure_ascii=False), encoding="utf-8")
        subprocess.run([args.chrome, f"--user-data-dir={work}/packer", "--no-first-run", "--no-default-browser-check",
                        f"--pack-extension={folder}", f"--pack-extension-key={key}"], check=True, timeout=60)
        crx = folder.with_suffix(".crx").read_bytes()
        if crx[:8] != b"Cr24\x03\0\0\0" or public not in crx[12:12+int.from_bytes(crx[8:12], "little")]:
            raise ValueError("Chrome did not produce the expected CRX3 identity.")
        with zipfile.ZipFile(folder.with_suffix(".crx")) as archive:
            if json.loads(archive.read("manifest.json")) != manifest or archive.testzip():
                raise ValueError("Check the packed manifest and files.")
        stage = root / "artifacts/extension" / ("cloudflare-" + version)
        package = stage / "public/family-pc"
        package.mkdir(parents=True, exist_ok=False)
        (package / ("family-pc-" + version + ".crx")).write_bytes(crx)
        (package / "updates.xml").write_text(xml, encoding="utf-8")
        (stage / "public/_headers").write_text(
            "/family-pc/*.crx\n  Content-Type: application/x-chrome-extension\n  Cache-Control: public, max-age=31536000, immutable\n"
            "/family-pc/updates.xml\n  Content-Type: application/xml\n  Cache-Control: no-cache\n", encoding="utf-8")
        (stage / "wrangler.json").write_text(json.dumps({"name": "family-pc-updates", "compatibility_date": "2026-01-01",
            "assets": {"directory": "./public"}, "observability": {"enabled": False}}, indent=2), encoding="utf-8")
        review = dict(folder=str(stage), url=feed, id=args.id, version=version, sha256=hashlib.sha256(crx).hexdigest())
        (stage / "review.json").write_text(json.dumps(review, indent=2), encoding="utf-8")
        print(json.dumps(review))


if __name__ == "__main__":
    main()
