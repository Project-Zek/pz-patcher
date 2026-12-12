using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

internal sealed class GraphicsPreset
{
    internal static readonly GraphicsPreset[] Choices = {
        new GraphicsPreset("Low", 512, "bilinear", "off", 0, 0),
        new GraphicsPreset("Mid", 1024, "8", "4x", 65, 45),
        new GraphicsPreset("Max", 2048, "16", "8x", 100, 100)
    };

    internal readonly string Name, Id, Filtering, Antialiasing;
    internal readonly int VideoMemory, Intensity, Bloom;

    private GraphicsPreset(string name, int memory, string filtering, string antialiasing, int intensity, int bloom)
    {
        Name = name;
        Id = name.ToLowerInvariant();
        VideoMemory = memory;
        Filtering = filtering;
        Antialiasing = antialiasing;
        Intensity = intensity;
        Bloom = bloom;
    }

    public override string ToString()
    {
        string memory = VideoMemory < 1024 ? VideoMemory + " MB" : (VideoMemory / 1024) + " GB";
        return Name + " (" + memory + " texture memory)";
    }
}

internal static partial class Client
{
    private sealed class StagedIniFile
    {
        internal readonly string Name, Target, Staged;
        internal readonly byte[] Original;
        internal byte[] Updated;

        internal StagedIniFile(string name, string stage, byte[] initial)
        {
            Name = name;
            Target = PathFor(name);
            Staged = Path.Combine(stage, name);
            Original = File.Exists(Target) ? File.ReadAllBytes(Target) : null;
            File.WriteAllBytes(Staged, Original ?? initial);
        }

        internal void CheckCurrent(byte[] expected)
        {
            if (File.Exists(Target) != (expected != null) ||
                (expected != null && !File.ReadAllBytes(Target).SequenceEqual(expected)))
                throw new IOException(Name + " changed in another program. Reopen the patcher and try again.");
        }

        internal void Install()
        {
            CheckCurrent(Original);
            if (Original == null) File.Move(Staged, Target);
            else File.Replace(Staged, Target, null, true);
        }

        internal void RollBack(string backup)
        {
            CheckCurrent(Updated);
            if (Original == null) File.Delete(Target);
            else {
                File.Copy(Path.Combine(backup, Name), Staged, true);
                File.Replace(Staged, Target, null, true);
            }
        }
    }

    internal static void ApplyGraphicsPreset(string renderer, GraphicsPreset preset)
    {
        if (preset == null) throw new ArgumentException("Choose Low, Mid or Max.");
        Verify();
        Idle();
        WriteGraphicsPreset(renderer, preset);
    }

    private static void SetVerifiedValue(string file, string section, string key, string value)
    {
        SetIniAt(file, section, key, value);
        if (!String.Equals(ReadIni(file, section, key), value, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Could not verify " + key + " in " + Path.GetFileName(file) + ".");
    }

    internal static bool WriteGraphicsPreset(string renderer, GraphicsPreset preset)
    {
        if (renderer != "keep" && renderer != "d3d11" && renderer != "d3d12" && renderer != "d3d12-quality")
            throw new ArgumentException("Choose a supported renderer.");
        byte[] template = EmbeddedBytes("ProjectZek.Graphics." + (renderer == "keep" ? "d3d11" : renderer));
        return EditIniFiles(stage => {
            var wrapper = new StagedIniFile("dgVoodoo.conf", stage, template);
            var zeal = new StagedIniFile("zeal.ini", stage, new byte[0]);
            if (renderer != "keep") {
                // These are the backend-specific choices in the bundled renderer templates.
                // Filtering and anti-aliasing are managed by the selected quality preset.
                string defaults = Path.Combine(stage, "renderer.ini");
                File.WriteAllBytes(defaults, template);
                CopyRendererValue(defaults, wrapper.Staged, "General", "OutputAPI");
                if (WineSupport.Active && renderer == "d3d11") {
                    CopyRendererValue(defaults, wrapper.Staged, "General", "FullScreenMode");
                    CopyRendererValue(defaults, wrapper.Staged, "General", "CaptureMouse");
                    CopyRendererValue(defaults, wrapper.Staged, "General", "CenterAppWindow");
                }
                CopyRendererValue(defaults, wrapper.Staged, "GeneralExt", "PresentationModel");
                CopyRendererValue(defaults, wrapper.Staged, "DirectXExt", "Default3DRenderFormat");
                CopyRendererValue(defaults, wrapper.Staged, "DirectXExt", "DitheringEffect");
            }
            SetVerifiedValue(wrapper.Staged, "DirectX", "VRAM", preset.VideoMemory.ToString(CultureInfo.InvariantCulture));
            SetVerifiedValue(wrapper.Staged, "DirectX", "Filtering", preset.Filtering);
            SetVerifiedValue(wrapper.Staged, "DirectX", "Antialiasing", preset.Antialiasing);
            SetVerifiedValue(wrapper.Staged, "DirectX", "FastVideoMemoryAccess", "true");
            SetVerifiedValue(wrapper.Staged, "DirectX", "KeepFilterIfPointSampled", "true");

            const string section = "EnhancedGraphics";
            string enabled = preset.Intensity > 0 ? "TRUE" : "FALSE";
            SetVerifiedValue(zeal.Staged, section, "Enabled", enabled);
            SetVerifiedValue(zeal.Staged, section, "Intensity", preset.Intensity.ToString(CultureInfo.InvariantCulture));
            SetVerifiedValue(zeal.Staged, section, "Bloom", preset.Bloom.ToString(CultureInfo.InvariantCulture));
            SetVerifiedValue(zeal.Staged, section, "Atmosphere", enabled);
            SetVerifiedValue(zeal.Staged, section, "SkySmoothing", enabled);
            return SaveIniFiles("Graphics", wrapper, zeal);
        });
    }

    internal static bool RepairStartupSettings()
    {
        ProjectZekClassic.ClassicFix.ClientRoot(Root);
        Idle();
        if (!File.Exists(PathFor("eqclient.ini"))) throw new IOException("Restore eqclient.ini from the base client, then retry.");
        return EditIniFiles(stage => {
            var config = new StagedIniFile("eqclient.ini", stage, new byte[0]);
            SetVerifiedValue(config.Staged, "Defaults", "Sound", "TRUE");
            return SaveIniFiles("Startup", config);
        });
    }

    private static bool EditIniFiles(Func<string, bool> edit)
    {
        Directory.CreateDirectory(PathFor("LaunchSupport"));
        using (var gate = new FileStream(PathFor("LaunchSupport/settings.lock"), FileMode.OpenOrCreate,
                                         FileAccess.ReadWrite, FileShare.None)) {
            string stage = PathFor("LaunchSupport/settings-stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try {
                return edit(stage);
            }
            finally {
                try { Directory.Delete(stage, true); }
                catch (IOException e) { Log("Could not remove temporary settings: " + e.Message); }
                catch (UnauthorizedAccessException e) { Log("Could not remove temporary settings: " + e.Message); }
            }
        }
    }

    private static void CopyRendererValue(string defaults, string target, string section, string key)
    {
        string value = ReadIni(defaults, section, key);
        if (value.Length == 0) throw new IOException("The renderer template is missing " + key + ".");
        SetVerifiedValue(target, section, key, value);
    }

    private static bool SaveIniFiles(string backupPrefix, params StagedIniFile[] files)
    {
        var changed = new List<StagedIniFile>();
        foreach (var file in files) {
            file.Updated = File.ReadAllBytes(file.Staged);
            file.CheckCurrent(file.Original);
            if (file.Original == null || !file.Original.SequenceEqual(file.Updated)) changed.Add(file);
        }
        if (changed.Count == 0) return false;

        string backup = PathFor("LaunchSupport/backups/" + backupPrefix + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") +
                                "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        foreach (var file in changed) {
            file.CheckCurrent(file.Original);
            if (file.Original != null) File.WriteAllBytes(Path.Combine(backup, file.Name), file.Original);
        }
        var installed = new List<StagedIniFile>();
        try {
            foreach (var file in changed) {
                file.Install();
                installed.Add(file);
            }
            foreach (var file in files) file.CheckCurrent(file.Updated);
        }
        catch (Exception error) {
            try {
                installed.Reverse();
                foreach (var file in installed) file.RollBack(backup);
            }
            catch (Exception rollbackError) {
                throw new IOException("Settings could not be fully restored. Backups are in " + backup,
                                      new AggregateException(error, rollbackError));
            }
            throw;
        }
        return true;
    }
}
