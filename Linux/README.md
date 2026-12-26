# Project Zek on Linux

This beta runs the Project Zek patcher and the Windows game client through
[Lutris](https://lutris.net/downloads/) and Wine. It still needs an in-game
test on Linux.

## Install and play

Get **Project-Zek-Linux-Beta.zip** from the Project Zek team or look for it
under [Releases](https://github.com/Project-Zek/pz-patcher/releases). The
installer needs the `Patcher/` folder inside that ZIP. Downloading the YAML
file alone will leave the launcher missing.

You need your original TAKPv22 Windows client ZIP, the Lutris Wine runner,
and Vulkan support for the default DXVK graphics mode.

1. Extract **Project-Zek-Linux-Beta.zip**. Leave the TAKPv22 ZIP compressed.
2. In Lutris, choose **+** and **Install from a local install script**.
   Open `Install-Project-Zek.yml` and choose a new, empty folder.
3. Select your TAKPv22 ZIP when prompted. Accept Wine Mono if prompted.
4. Start **Project Zek** in Lutris. Wait for the update to finish and press
   **Play**. Launch the same Lutris entry for future updates.

For a black screen, try **Graphics & display** > **WineD3D** and **Low**.
See [START-HERE.txt](START-HERE.txt) for help with an existing Linux install,
missing files, or a patcher that won't open.

## How updates work

Lutris gives Project Zek a separate Wine environment. The patcher saves Wine
preferences in `eqemupatcher-linux.yml`. Both platforms use the same
[file list](https://raw.githubusercontent.com/Project-Zek/pz-patcher/main/filelist.yml)
and the same `eqgame.dll`. To compare the installed DLL with the corresponding
Windows release, open **Client fixes** > **Show file hashes**.

## Build the player ZIP

Maintainers need Windows PowerShell, Visual Studio 2022 with the .NET
Framework 4.8 build tools, and Python 3. Run these commands from the root of
a clean checkout that includes Wine support. Use a fresh output directory for
each build.

```powershell
$out = Join-Path $env:TEMP ("pz-linux-" + [guid]::NewGuid())
$build = Join-Path $out "patcher"
$zip = Join-Path $out "Project-Zek-Linux-Beta.zip"
.\Patcher-Source\Build-Patcher.ps1 -Online -Version 1.0.22.0 -ManifestUrl "https://raw.githubusercontent.com/Project-Zek/pz-patcher/main/filelist.yml" -OutputDirectory $build
python .\Linux\Package-Linux.py $build $zip
```

The packager checks for Wine support and the shared manifest URL. It includes
only the installer, player guide, patcher executable, and patcher configuration.
Keep game files in the shared Windows snapshot. Attach the ZIP to a GitHub
prerelease when it is ready for testers.

Before promoting the beta, test a fresh install and a second launch on Linux.
Compare the DLL hash, log in, enter the world, check mouse capture, zone, and
camp. Record the Wine runner, GPU, and renderer with any failure.
