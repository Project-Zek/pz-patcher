"""Exercise the compiled Windows patcher against copies of a player's INIs."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--patcher", type=Path, required=True)
    parser.add_argument("--client", type=Path, required=True, help="Client containing dgVoodoo.conf, zeal.ini and eqclient.ini")
    parser.add_argument("--output", type=Path, required=True, help="New folder for the disposable client")
    parser.add_argument("--csc", default=r"C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\Roslyn\csc.exe")
    args = parser.parse_args()
    patcher, output = args.patcher.resolve(), args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    for name in ("dgVoodoo.conf", "zeal.ini", "eqclient.ini"):
        shutil.copyfile(args.client / name, output / name)
    for name in ("eqgame.exe", "eqmain.dll", "eqgfx_dx8.dll", "mss32.dll", "Zeal.asi", "eqgame.dll", "eqw.dll", "D3D8.dll"):
        (output / name).write_bytes(b"fixture")
    harness = output / "GraphicsPresetTests.exe"
    shutil.copyfile(patcher.with_suffix(".exe.config"), harness.with_suffix(".exe.config"))
    env = {key.upper(): value for key, value in os.environ.items()}
    source = Path(__file__).with_name("GraphicsPresetTests.cs").resolve()
    subprocess.run([args.csc, "/nologo", "/platform:x86", "/warnaserror+", "/reference:System.Windows.Forms.dll",
                    "/out:" + str(harness), str(source)], cwd=output, env=env, check=True)
    subprocess.run([str(harness), str(patcher), str(output)], cwd=output, env=env, check=True, timeout=90)


if __name__ == "__main__":
    main()
