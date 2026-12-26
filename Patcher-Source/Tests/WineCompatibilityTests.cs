using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Runs in a disposable folder. The simulated Wine flag is set only inside
// the test process. No game executable is launched.
class WineCompatibilityTests
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic |
                               BindingFlags.Static | BindingFlags.Instance;

    static object Call(Type type, object instance, string method, params object[] args)
    {
        try { return type.GetMethod(method, Flags).Invoke(instance, args); }
        catch (TargetInvocationException error) { throw error.InnerException; }
    }

    static void Check(bool success, string name)
    {
        if (!success) throw new Exception(name);
        Console.WriteLine("PASS\t" + name);
    }

    static void Install(Assembly assembly, string root, string feed)
    {
        var transactionType = assembly.GetType("EQEmu_Patcher.PatchTransaction", true);
        var fileType = assembly.GetType("EQEmu_Patcher.PatchFile", true);
        var transaction = Activator.CreateInstance(transactionType, Flags, null, new object[] { root, true }, null);
        var files = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(fileType));
        foreach (string row in File.ReadLines("changes.tsv")) {
            string[] parts = row.Split('\t');
            files.Add(Activator.CreateInstance(fileType, Flags, null,
                new object[] { parts[0], parts[1], Int64.Parse(parts[2]) }, null));
        }
        var update = (Task)Call(transactionType, transaction, "ApplyAsync", files, new string[0],
            new Uri(feed), CancellationToken.None, new Action<int>(_ => {}), new Action<string>(_ => {}));
        update.GetAwaiter().GetResult();
    }

    [STAThread]
    static int Main(string[] args)
    {
        try {
            var assembly = Assembly.LoadFrom(args[0]);
            var client = assembly.GetType("Client", true);
            var wine = assembly.GetType("WineSupport", true);
            var ini = assembly.GetType("EQEmu_Patcher.IniLibrary", true);
            var main = assembly.GetType("EQEmu_Patcher.MainForm", true);
            string root = Directory.GetCurrentDirectory();
            client.GetField("Root", Flags).SetValue(null, root);
            var active = wine.GetField("Active", Flags);
            Check(!(bool)active.GetValue(null), "Windows does not enable Wine settings");
            bool simulate = args[1] == "wine";
            if (simulate) active.SetValue(null, true);

            Install(assembly, root, args[2]);
            Call(client, null, "Verify");
            Call(wine, null, "CheckClientFolder");
            Call(ini, null, "Load");
            var settings = ini.GetField("instance", Flags).GetValue(null);
            Check((string)ini.GetProperty("AutoPatch").GetValue(settings) == (simulate ? "true" : "false"),
                  "First-run auto patch setting");
            Check(File.Exists(simulate ? "eqemupatcher-linux.yml" : "eqemupatcher.yml"), "Platform preferences created");
            Check(!File.Exists(simulate ? "eqemupatcher.yml" : "eqemupatcher-linux.yml"), "Other platform settings untouched");
            using (var form = (Form)Activator.CreateInstance(main)) {
                Call(main, form, "VerifyManifestBeforePlay");
                var graphics = (Form)main.GetField("graphicsDisplay", Flags).GetValue(form);
                Call(graphics.GetType(), graphics, "LoadOptions");
                var renderers = (ComboBox)graphics.Controls.Find("graphicsChoice", true).Single();
                Check(renderers.Items.Count == (simulate ? 3 : 4), "Renderer options");
                Check(renderers.Items[1].ToString().Contains(simulate ? "WineD3D" : "DirectX 12"), "Renderer labels");
                if (simulate) {
                    renderers.SelectedIndex = 1;
                    Check(File.ReadAllText("eqemupatcher-linux.yml").Contains("wine-opengl"), "Fallback persists");
                }
                string text = File.ReadAllText("filelist.yml");
                string md5 = (string)Call(assembly.GetType("EQEmu_Patcher.PatchTransaction"), null, "Md5", "eqgame.dll");
                File.WriteAllText("filelist.yml", text.Replace(md5, new string('0', 32)));
                try {
                    Call(main, form, "VerifyManifestBeforePlay");
                    throw new Exception("Mismatched eqgame.dll hash accepted");
                }
                catch (IOException error) { Check(error.Message.Contains("eqgame.dll"), "Mismatched eqgame.dll hash blocks Play"); }
                finally { File.WriteAllText("filelist.yml", text); }
            }
            var fixes = assembly.GetType("EQEmu_Patcher.ClientFixesForm", true);
            using (var dialog = (Form)Activator.CreateInstance(fixes, true)) {
                Check(dialog.Controls.Find("defenderOptions", true).Any() != simulate, "Defender controls only on Windows");
                Check(dialog.Controls.Find("wineDetails", true).Any() == simulate, "Wine file hash diagnostics");
            }
            var choices = (Array)assembly.GetType("GraphicsPreset").GetField("Choices", Flags).GetValue(null);
            foreach (var choice in choices)
                Call(client, null, "WriteGraphicsPreset", "d3d11", choice);
            string capture = (string)Call(client, null, "ReadIni", Path.Combine(root, "dgVoodoo.conf"), "General", "CaptureMouse");
            Check(capture == (simulate ? "false" : "true"), "Mouse capture defaults stay platform-specific");
            Check(File.ReadAllText("zeal.ini").Contains("Personal=keep"), "Custom settings survive presets");
            if (simulate) {
                Check((string)Call(wine, null, "WrapperMode", "wine-opengl") == "d3d11", "OpenGL uses D3D11 template");
                var original = Environment.GetEnvironmentVariable("WINEDLLOVERRIDES");
                string rules = (string)Call(wine, null, "GameOverrides", "d3d8.dll,d3d9=b;dxgi,d3d11=n;winemenubuilder=", true);
                Check(rules == "d3d9=b;winemenubuilder=;d3d8=n;d3d11,dxgi=b", "Existing unrelated DLL overrides survive");
                foreach (bool fallback in new[] { false, true }) {
                    var game = (ProcessStartInfo)Call(wine, null, "GameStartInfo", fallback);
                    Check(game.FileName == Path.Combine(root, "eqgame.exe") && game.Arguments == "patchme" &&
                          game.WorkingDirectory == root && !game.UseShellExecute, "Client path and launch arguments");
                    var overrides = game.EnvironmentVariables["WINEDLLOVERRIDES"];
                    Check(overrides.Contains("d3d8=n") && overrides.Contains("d3d11,dxgi=b") == fallback, "Per-game graphics overrides");
                }
                Check(Environment.GetEnvironmentVariable("WINEDLLOVERRIDES") == original, "Parent environment preserved");
                Check(((string)Call(wine, null, "ClientDetails")).Contains(args[3]), "Displayed SHA-256 matches Windows eqgame.dll");
            }
            return 0;
        } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
