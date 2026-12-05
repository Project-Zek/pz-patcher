using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

// Run against a disposable client fixture containing the three INIs and the required launch files.
class GraphicsPresetTests
{
    const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    static Assembly assembly;
    static Type client, ini;
    static string root, wrapper, zeal, game;
    static int checks;

    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    static void Test(string name, Action run) { run(); checks++; Console.WriteLine("PASS\t" + name); }
    static object Call(Type type, object target, string name, params object[] args) {
        try { return type.GetMethod(name, Flags).Invoke(target, args); }
        catch (TargetInvocationException error) { throw error.InnerException; }
    }
    static void Expect<T>(Action action) where T : Exception {
        try { action(); } catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
    static void Value(string file, string section, string key, string expected) {
        var actual = (string)Call(client, null, "ReadIni", file, section, key);
        Check(String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase), section + "/" + key + " = " + actual + ", expected " + expected);
    }
    static void Set(string file, string section, string key, string value) {
        Call(client, null, "SetIniAt", file, section, key, value, false);
    }
    static int Backups(string prefix) {
        string path = Path.Combine(root, "LaunchSupport/backups");
        return Directory.Exists(path) ? Directory.GetDirectories(path, prefix + "-*").Length : 0;
    }
    static void SameFile(string path, byte[] original) { Check(original.SequenceEqual(File.ReadAllBytes(path)), "Unexpected changes in " + path); }
    static T Find<T>(Control parent, string name) where T : Control { return (T)parent.Controls.Find(name, true).Single(); }
    static void Click(Button button) { Call(typeof(Button), button, "OnClick", EventArgs.Empty); }
    static Form Create(string type) { return (Form)Activator.CreateInstance(assembly.GetType("EQEmu_Patcher." + type, true), true); }

    [STAThread] static int Main(string[] args) {
        try {
            Application.EnableVisualStyles();
            assembly = Assembly.LoadFrom(args[0]);
            root = Path.GetFullPath(args[1]);
            client = assembly.GetType("Client", true);
            client.GetField("Root", Flags).SetValue(null, root);
            ini = assembly.GetType("EQEmu_Patcher.IniLibrary", true);
            wrapper = Path.Combine(root, "dgVoodoo.conf");
            zeal = Path.Combine(root, "zeal.ini");
            game = Path.Combine(root, "eqclient.ini");
            var presets = (Array)assembly.GetType("GraphicsPreset").GetField("Choices", Flags).GetValue(null);
            var yaml = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "eqemupatcher.yml");
            File.WriteAllText(yaml, "graphicsMode: keep\nframeLimit: 165\ndisplayResolution: 1600x900\nclientVersion: Rain_Of_Fear\nautoPlay: true\nautoPatch: true\n");
            Call(ini, null, "Load");
            Set(wrapper, "GeneralExt", "FPSLimit", "83");
            Set(wrapper, "General", "OutputAPI", "d3d12_fl12_0");
            Set(zeal, "Zeal", "FPS", "144");
            Set(zeal, "Player", "Sentinel", "personal");
            var originalGame = File.ReadAllBytes(game);
            byte[] originalWrapper = File.ReadAllBytes(wrapper), originalZeal = File.ReadAllBytes(zeal);
            using (var graphics = Create("GraphicsDisplayForm")) {
                Call(graphics.GetType(), graphics, "LoadOptions");
                var quality = Find<ComboBox>(graphics, "qualityChoice");
                var apply = Find<Button>(graphics, "applyQuality");
                Test("old patcher preferences start with the existing graphics settings", () => {
                    Check(quality.SelectedIndex == 0 && !apply.Enabled, "Preset unexpectedly active");
                    SameFile(wrapper, originalWrapper); SameFile(zeal, originalZeal);
                });
                string[,] expected = { {"512","bilinear","off","FALSE","0","0"}, {"1024","8","4x","TRUE","65","45"}, {"2048","16","8x","TRUE","100","100"} };
                for (int i = 0; i < 3; i++) {
                    int row = i;
                    Test("Apply preset writes " + presets.GetValue(row) + " and preserves both limiters, renderer and player settings", () => {
                        quality.SelectedIndex = row + 1;
                        Click(apply);
                        Check(Find<Label>(graphics, "displayHint").Text.Contains("preset saved"), Find<Label>(graphics, "displayHint").Text);
                        Value(wrapper, "DirectX", "VRAM", expected[row,0]); Value(wrapper, "DirectX", "Filtering", expected[row,1]);
                        Value(wrapper, "DirectX", "Antialiasing", expected[row,2]); Value(wrapper, "DirectX", "FastVideoMemoryAccess", "true");
                        Value(wrapper, "DirectX", "KeepFilterIfPointSampled", "true");
                        foreach(string key in new[]{"Enabled", "Atmosphere", "SkySmoothing"}) Value(zeal, "EnhancedGraphics", key, expected[row,3]);
                        Value(zeal, "EnhancedGraphics", "Intensity", expected[row,4]); Value(zeal, "EnhancedGraphics", "Bloom", expected[row,5]);
                        Value(wrapper, "GeneralExt", "FPSLimit", "83"); Value(wrapper, "General", "OutputAPI", "d3d12_fl12_0");
                        Value(zeal, "Zeal", "FPS", "144"); Value(zeal, "Player", "Sentinel", "personal"); SameFile(game, originalGame);
                        var saved = File.ReadAllText(yaml);
                        Check(saved.Contains("165") && saved.Contains("1600x900") && saved.Contains("qualityPreset: " + new[]{"low","mid","max"}[row]), "Saved player choices lost");
                        if (row == 0) {
                            var backup = Directory.GetDirectories(Path.Combine(root,"LaunchSupport/backups"), "Graphics-*").Single();
                            SameFile(Path.Combine(backup,"dgVoodoo.conf"), originalWrapper); SameFile(Path.Combine(backup,"zeal.ini"), originalZeal);
                        }
                    });
                }
                Test("reopening restores the selected preset and repeated Apply is byte-identical", () => {
                    Call(ini, null, "Load"); Call(graphics.GetType(), graphics, "LoadOptions");
                    Check(quality.SelectedIndex == 3, "Max preference lost");
                    var w = File.ReadAllBytes(wrapper); var z = File.ReadAllBytes(zeal); int count = Backups("Graphics");
                    Click(apply); SameFile(wrapper, w); SameFile(zeal, z); Check(Backups("Graphics") == count, "Extra backup");
                });
            }
            Test("a locked second file rolls the first file back", () => {
                var w = File.ReadAllBytes(wrapper); var z = File.ReadAllBytes(zeal);
                using (File.Open(zeal, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Expect<IOException>(() => Call(client, null, "WriteGraphicsPreset", "keep", presets.GetValue(0)));
                SameFile(wrapper, w); SameFile(zeal, z);
            });
            Test("Play preparation honors each explicit renderer and preserves the FPS values", () => {
                Set(game,"Defaults","NewUI","FALSE"); Set(game,"Defaults","UISkin","my-custom-skin");
                foreach(string renderer in new[]{"d3d11","d3d12","d3d12-quality"}) {
                    Call(client, null, "PrepareForLaunch", renderer, false, presets.GetValue(2));
                    var template = Path.Combine(root, "expected-renderer.ini");
                    File.WriteAllBytes(template, (byte[])Call(client, null, "EmbeddedBytes", "ProjectZek.Graphics." + renderer));
                    foreach(var pair in new[]{new[]{"General","OutputAPI"},new[]{"GeneralExt","PresentationModel"},new[]{"DirectXExt","Default3DRenderFormat"},new[]{"DirectXExt","DitheringEffect"}})
                        Value(wrapper, pair[0], pair[1], (string)Call(client,null,"ReadIni",template,pair[0],pair[1]));
                    Value(wrapper,"DirectX","VRAM","2048"); Value(wrapper,"GeneralExt","FPSLimit","83"); Value(zeal,"Zeal","FPS","144");
                    Value(game,"Defaults","NewUI","FALSE"); Value(game,"Defaults","UISkin","my-custom-skin");
                }
            });
            Test("an unsupported renderer is rejected before changing files", () => {
                var w = File.ReadAllBytes(wrapper); var z = File.ReadAllBytes(zeal);
                Expect<ArgumentException>(() => Call(client, null, "WriteGraphicsPreset", "invalid", presets.GetValue(0)));
                SameFile(wrapper, w); SameFile(zeal, z);
            });
            Test("missing graphics files are seeded and Zeal keeps control of the FPS default", () => {
                File.Delete(wrapper); File.Delete(zeal);
                Call(client,null,"WriteGraphicsPreset","keep",presets.GetValue(1));
                Value(wrapper,"DirectX","VRAM","1024"); Value(zeal,"Zeal","FPS",""); Value(zeal,"EnhancedGraphics","Bloom","45");
            });
            Test("Client fixes checks local files and repairs only the startup preferences with a backup", () => {
                Set(game,"Defaults","Sound","FALSE"); Set(game,"Defaults","NewUI","FALSE"); Set(game,"Player","Sentinel","mine");
                var old = File.ReadAllBytes(game); var w = File.ReadAllBytes(wrapper); var z = File.ReadAllBytes(zeal);
                using(var fixes = Create("ClientFixesForm")) {
                    Check(Find<TextBox>(fixes,"clientStatus").Text.Contains("Required client files are present"), "Missing setup result");
                    Check(Find<Button>(fixes,"runtimeInstall").Enabled && Find<Button>(fixes,"defenderOptions").Enabled,"Missing client fixes");
                    Click(Find<Button>(fixes,"repairStartup"));
                    Value(game,"Defaults","Sound","TRUE"); Value(game,"Defaults","NewUI","FALSE"); Value(game,"Defaults","UISkin","my-custom-skin"); Value(game,"Player","Sentinel","mine");
                    var backup = Directory.GetDirectories(Path.Combine(root,"LaunchSupport/backups"),"Startup-*").Single();
                    SameFile(Path.Combine(backup,"eqclient.ini"),old); SameFile(wrapper,w); SameFile(zeal,z);
                    Click(Find<Button>(fixes,"repairStartup")); Check(Backups("Startup")==1,"Duplicate startup backup");
                }
            });
            Test("Classic fixes shows both supplied download URLs and installation steps", () => {
                var type = assembly.GetType("ProjectZekClassic.ClassicFixForm",true);
                using(var form = (Form)Activator.CreateInstance(type,root)) {
                    Check((string)Find<Button>(form,"downloadMusic").Tag=="https://drive.proton.me/urls/TTH8YCG680#216dwTCU8xkC","Music URL");
                    Check((string)Find<Button>(form,"downloadHd").Tag=="https://drive.google.com/file/d/0ByJldqMGux7CVUh6a2taTWlndmM/view?resourcekey=0-CzMD3Z47SRVJ6NNjLXql5w","HD URL");
                    Check(Find<Label>(form,"downloadMusicGuide").Text.Contains("LaunchSupport") && Find<Label>(form,"downloadHdGuide").Text.Contains("install.bat"),"Install guidance missing");
                    Check(form.Controls.Find("defenderOptions",true).Length == 0 && !form.Controls.OfType<Button>().Any(b=>b.Text.Contains("Defender")),"Defender remains under Classic fixes");
                }
            });
            Test("offline setup opens all three settings pages with automatic patch and play disabled", () => {
                Check(!File.Exists(Path.Combine(root,"filelist-review.yml")),"Use a fixture without a review manifest");
                var main = assembly.GetType("EQEmu_Patcher.MainForm",true);
                main.GetField("OfflineReview",Flags).SetValue(null,true);
                using(var form=(Form)Activator.CreateInstance(main)) {
                    var handle=form.Handle;
                    ((Task)Call(main,form,"InitializeAsync")).GetAwaiter().GetResult();
                    foreach(string name in new[]{"graphicsDisplay","classicFixes","clientFixes"}) Check(Find<Button>(form,name).Enabled,name+" is disabled");
                    foreach(string name in new[]{"btnStart","btnCheck","chkAutoPlay","chkAutoPatch"}) Check(!Find<Control>(form,name).Enabled,name+" is enabled");
                }
            });
            Console.WriteLine("SUMMARY\t" + checks + " passed.");
            return 0;
        } catch(Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
