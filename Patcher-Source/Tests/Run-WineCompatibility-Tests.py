"""Exercise the compiled patcher against a local Windows release in disposable folders."""
import argparse
from functools import partial
from hashlib import sha256
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
import os
from pathlib import Path
import runpy
import shutil
import subprocess
from threading import Thread


TESTS = Path(__file__).resolve().parent
ROOT = TESTS.parents[1]
RUNTIME = ("eqgame.dll", "Zeal.asi", "eqw.dll", "D3D8.dll")


class FixtureHandler(SimpleHTTPRequestHandler):
    def log_message(self, *args):
        pass


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--patcher", type=Path, required=True)
    parser.add_argument("--previous", type=Path, required=True, help="Windows client snapshot")
    parser.add_argument("--release", type=Path, required=True, help="Windows v9 release directory")
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--csc", default=r"C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe")
    args = parser.parse_args()
    patcher, previous, release = [path.resolve() for path in (args.patcher, args.previous, args.release)]
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    snapshot = output / "client" / "v9"
    shutil.copytree(previous, snapshot)
    for name in RUNTIME:
        shutil.copyfile(release / name, snapshot / name)
    shutil.copytree(release / "uifiles" / "zeal", snapshot / "uifiles" / "zeal", dirs_exist_ok=True)
    build = runpy.run_path(str(ROOT / "tools" / "Build-Client-Manifest.py"))["build"]
    manifest, rows = build(output, "v9", "Shared-Windows-v9-test")
    changed = [r for r in rows if not (previous / r["path"]).is_file() or
               (previous / r["path"]).read_bytes() != (snapshot / r["path"]).read_bytes()]
    eqgame_hash = sha256((release / "eqgame.dll").read_bytes()).hexdigest()
    print(f"Shared release: {len(rows)} files, {len(changed)} changes, eqgame.dll SHA-256 {eqgame_hash}", flush=True)
    env = {key.upper(): value for key, value in os.environ.items()}
    # Avoid forwarding private test paths to a configured network proxy.
    env["NO_PROXY"] = "127.0.0.1,localhost"
    harness = output / "WineCompatibilityTests.exe"
    subprocess.run([args.csc, "/nologo", "/platform:x86", "/warnaserror+", "/reference:System.Windows.Forms.dll",
                    "/out:" + str(harness), str(TESTS / "WineCompatibilityTests.cs")], env=env, check=True)
    with ThreadingHTTPServer(("127.0.0.1", 0), partial(FixtureHandler, directory=str(snapshot))) as server:
        thread = Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            for mode in ("windows", "wine"):
                print("Testing " + mode + " settings", flush=True)
                client = output / (mode + " client")
                shutil.copytree(previous, client)
                for name in ("eqgame.exe", "eqmain.dll", "eqgfx_dx8.dll", "mss32.dll"):
                    (client / name).write_bytes(b"test fixture, never executed")
                (client / "filelist.yml").write_text(manifest, encoding="utf-8")
                (client / "changes.tsv").write_text("".join(
                    f"{r['path']}\t{r['md5']}\t{r['bytes']}\n" for r in changed), encoding="utf-8")
                (client / "dgVoodoo.conf").write_bytes((release / "dgVoodoo-D3D11.conf").read_bytes())
                (client / "zeal.ini").write_bytes(b"[Player]\r\nPersonal=keep\r\n")
                test = client / harness.name
                shutil.copyfile(harness, test)
                shutil.copyfile(patcher.with_suffix(".exe.config"), test.with_suffix(".exe.config"))
                subprocess.run([str(test), str(patcher), mode, f"http://127.0.0.1:{server.server_port}/", eqgame_hash],
                               env=env, cwd=client, check=True, timeout=100)
                for row in rows:
                    name = row["path"]
                    if (client / name).read_bytes() != (snapshot / name).read_bytes():
                        raise RuntimeError(f"{mode} differed from Windows release: {name}")
                print(f"PASS\tAll {len(rows)} files match the Windows release byte-for-byte", flush=True)
        finally:
            server.shutdown()
            thread.join()


if __name__ == "__main__":
    main()
