"""Package a compiled online patcher for Lutris. Game files stay on the shared feed."""
import argparse
from pathlib import Path
from xml.etree import ElementTree
from zipfile import ZIP_DEFLATED, ZipFile


HERE = Path(__file__).resolve().parent
MANIFEST = "https://raw.githubusercontent.com/Project-Zek/pz-patcher/main/filelist.yml"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path, help="Output directory from Build-Patcher.ps1 -Online")
    parser.add_argument("output", type=Path, help="New player ZIP")
    args = parser.parse_args()
    exe = args.build / "Project-Zek-Patcher.exe"
    config = exe.with_suffix(".exe.config")
    endpoint = ElementTree.parse(config).find("./appSettings/add[@key='ManifestUrl']")
    if endpoint is None or endpoint.get("value") != MANIFEST:
        parser.error("Use the same production filelist.yml as the Windows patcher.")
    if "wine_get_version".encode("utf-16le") not in exe.read_bytes():
        parser.error("The patcher is missing Wine support.")
    files = {
        "Install-Project-Zek.yml": HERE / "Install-Project-Zek.yml",
        "START-HERE.txt": HERE / "START-HERE.txt",
        "Patcher/" + exe.name: exe,
        "Patcher/" + config.name: config,
    }
    if args.output.exists():
        parser.error("Choose a new ZIP path.")
    args.output.parent.mkdir(exist_ok=True, parents=True)
    temp = args.output.with_suffix(".zip.partial")
    with ZipFile(temp, "x", ZIP_DEFLATED) as archive:
        for name, path in files.items():
            archive.write(path, name)
    with ZipFile(temp) as archive:
        if archive.namelist() != list(files) or any(
                archive.read(name) != path.read_bytes() for name, path in files.items()):
            raise RuntimeError("Player ZIP verification failed")
    temp.rename(args.output)
    print(args.output.resolve())


if __name__ == "__main__":
    main()
