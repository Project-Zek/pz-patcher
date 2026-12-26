using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

// The patch feed and every game binary come from the normal Windows release.
// Only the launcher's preferences and the child process environment differ.
internal static class WineSupport
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string name);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    static extern IntPtr GetProcAddress(IntPtr module, string name);

    internal static readonly bool Active =
        GetProcAddress(GetModuleHandle("ntdll.dll"), "wine_get_version") != IntPtr.Zero;

    internal const string OpenGL = "wine-opengl";
    internal const string RuntimeHelp =
        "In Lutris, select Project Zek, open Winetricks for this game and install vcrun2022. Then reopen the patcher.";

    internal static string WrapperMode(string mode)
    {
        return Active && mode == OpenGL ? "d3d11" : mode;
    }

    // Keep unrelated Lutris overrides, even when they share a comma-separated rule.
    // Set these only for EQ. Never change the Wine prefix or the player's shell.
    internal static string GameOverrides(string existing, bool useOpenGL)
    {
        var replace = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "d3d8" };
        if (useOpenGL) replace.UnionWith(new[] { "d3d11", "dxgi" });
        var rules = new List<string>();
        foreach (var rule in (existing ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)) {
            int equals = rule.IndexOf('=');
            if (equals < 0) { rules.Add(rule); continue; }
            var names = rule.Substring(0, equals).Split(',').Where(name => {
                string key = name.Trim();
                if (key.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    key = key.Substring(0, key.Length - 4);
                return !replace.Contains(key);
            }).ToArray();
            if (names.Length > 0) rules.Add(String.Join(",", names) + rule.Substring(equals));
        }
        rules.Add("d3d8=n");
        if (useOpenGL) rules.Add("d3d11,dxgi=b");
        return String.Join(";", rules);
    }

    internal static ProcessStartInfo GameStartInfo(bool useOpenGL)
    {
        var start = new ProcessStartInfo(Client.PathFor("eqgame.exe"), "patchme") {
            UseShellExecute = false, WorkingDirectory = Client.Root
        };
        start.EnvironmentVariables["WINEDLLOVERRIDES"] =
            GameOverrides(start.EnvironmentVariables["WINEDLLOVERRIDES"], useOpenGL);
        return start;
    }

    internal static void CheckClientFolder()
    {
        // A case-sensitive host can contain both D3D8.dll and d3d8.dll. Refuse
        // ambiguous files before patching so the loader and verifier agree.
        var required = new[] { "eqgame.exe", "eqmain.dll", "eqgfx_dx8.dll", "mss32.dll" };
        var critical = new HashSet<string>(required, StringComparer.OrdinalIgnoreCase) {
            "eqgame.dll", "eqw.dll", "Zeal.asi", "D3D8.dll", "uifiles", "eqclient.ini", "zeal.ini", "dgVoodoo.conf"
        };
        var names = Directory.EnumerateFileSystemEntries(Client.Root).Select(Path.GetFileName)
            .Where(critical.Contains).GroupBy(name => name, StringComparer.OrdinalIgnoreCase);
        foreach (var group in names) {
            if (group.Count() > 1)
                throw new IOException("Two names differ only by case. Keep one copy in the Linux client folder: " +
                                      String.Join(", ", group));
        }
        foreach (var name in required) {
            if (!File.Exists(Client.PathFor(name)))
                throw new IOException("Missing " + name + ". Choose the original TAKPv22 ZIP in Lutris, " +
                    "or place the patcher and its .config beside eqgame.exe in a separate Linux client folder.");
        }
    }

    internal static string ClientDetails()
    {
        var report = new StringBuilder("Project Zek | Wine" + Environment.NewLine);
        report.AppendLine(Client.HasRuntime() ? "x86 runtime present" : RuntimeHelp);
        using (var sha = SHA256.Create()) {
            foreach (var name in new[] { "eqgame.dll", "Zeal.asi", "eqw.dll", "D3D8.dll" }) {
                string path = Client.PathFor(name);
                if (!File.Exists(path)) { report.AppendLine(name + " missing"); continue; }
                using (var file = File.OpenRead(path)) {
                    string hash = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
                    report.AppendLine(name + " SHA-256 " + hash);
                }
            }
        }
        return report.ToString();
    }
}
