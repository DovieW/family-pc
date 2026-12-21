"""Exercise a real browser worker update across two disposable demo processes."""
import argparse
import json
import shutil
import signal
import socket
import subprocess
import tempfile
from contextlib import contextmanager
from pathlib import Path
from time import monotonic
from urllib.request import Request, urlopen

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("session", help="An already open, isolated Playwright CLI session")
parser.add_argument("--cli", default="playwright-cli")
args = parser.parse_args()
with socket.socket() as free:
    free.bind(("127.0.0.1", 0))
    port = free.getsockname()[1]
origin = f"http://127.0.0.1:{port}"


@contextmanager
def demo(folder):
    process = subprocess.Popen(["dotnet", str(folder / "FamilyPC.dll"), "showcase", str(port)])
    try:
        until = monotonic() + 12
        request = Request(origin + "/api/home", headers={"X-Family-PC": "1"})
        while True:
            try:
                with urlopen(request, timeout=2) as response:
                    if json.load(response).get("demo") is not True:
                        raise RuntimeError("Expected the synthetic demo.")
                    break
            except OSError:
                if process.poll() is not None or monotonic() > until:
                    raise
                try:
                    process.wait(timeout=.1)
                except subprocess.TimeoutExpired:
                    pass
        yield
    finally:
        if process.poll() is None:
            process.send_signal(signal.SIGINT)
            try:
                process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                process.kill()
                process.wait()


def browser(*command):
    out = subprocess.run([args.cli, "-s=" + args.session, *command], text=True,
                         capture_output=True, timeout=130, check=False)
    if out.returncode or "### Error" in out.stdout or (command[0] == "run-code" and "### Result" not in out.stdout):
        raise RuntimeError((out.stdout + out.stderr)[:1500])
    print(out.stdout.partition("### Ran Playwright code")[0].strip(), flush=True)


Path("artifacts").mkdir(exist_ok=True)
with tempfile.TemporaryDirectory(prefix="shell-", dir="artifacts") as temp:
    folder = Path(temp).resolve()
    shutil.copytree("src/FamilyPC/bin/Release/net10.0", folder, dirs_exist_ok=True)
    script = folder / "check.js"
    index = folder / "wwwroot/index.html"
    original = index.read_bytes()
    index.write_bytes(original.replace(b"<body>", b'<body data-sample="previous">'))
    with demo(folder):
        browser("goto", origin)
        script.write_text("""async page=>{
          await page.waitForFunction(()=>navigator.serviceWorker.controller && document.body.dataset.sample==='previous',
            null,{timeout:12000});
          const button=name=>page.getByRole('button',{name,exact:true});
          await button('Rules').click();
          await button('Add site').click();
          await page.getByLabel('Domain',{exact:true}).fill('unfinished.example');
          return 'A draft is open in the previous shell';
        }""")
        browser("run-code", "--filename=" + str(script))
    index.write_bytes(original)
    with demo(folder):
        script.write_text("""async page=>{
          const verify=()=>page.evaluate(()=>document.body.dataset.sample==='previous' &&
            document.querySelector('#sheet[open] input[name=site]')?.value==='unfinished.example');
          if(!await verify())throw Error('Lost the draft on restart');
          // No manual update request. Wait for the app's normal update check.
          await page.locator('#shellUpdate').waitFor({state:'visible',timeout:90000});
          if(!await verify())throw Error('Updated on top of an open draft');
          const cacheCount=()=>page.evaluate(async()=> (await caches.keys()).filter(k=>k.startsWith('family-pc-shell-')).length);
          if(await cacheCount()<2)throw Error('Missing staged shell');
          await page.getByRole('button',{name:'Close',exact:true}).click();
          await page.waitForFunction(()=>document.body && !document.body.dataset.sample &&
            document.querySelector('#status')?.textContent==='Local demo',null,{timeout:30000});
          if(await cacheCount()!==1)throw Error('Old shell still cached after idle reload');
          if(new URL(page.url()).hash!=='#rules')throw Error('Lost the current section after updating');
          return 'PASS automatic update discovery, draft protection, idle refresh, section and cache cleanup';
        }""")
        browser("run-code", "--filename=" + str(script))
