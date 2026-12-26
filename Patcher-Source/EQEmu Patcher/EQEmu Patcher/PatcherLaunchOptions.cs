using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace EQEmu_Patcher {
    public partial class MainForm {
        readonly GraphicsDisplayForm graphicsDisplay = new GraphicsDisplayForm();
        readonly TableLayoutPanel settingsBar = new TableLayoutPanel();
        bool launchWhenReady;

        void AddLaunchOptions() {
            ClientSize = new Size(640, 620);
            MinimumSize = new Size(656, 475);
            btnStart.SetBounds(525, 512, 95, 52);
            btnCheck.SetBounds(12, 512, 95, 52);
            progressBar.SetBounds(10, 580, 620, 30);
            chkAutoPatch.Location = new Point(140, 526);
            chkAutoPlay.Location = new Point(300, 526);
            chkAutoPatch.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            chkAutoPlay.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            txtList.MinimumSize = splashLogo.MinimumSize = Size.Empty;
            txtList.SetBounds(10, 6, 620, 439);
            splashLogo.Bounds = txtList.Bounds;
            splashLogo.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            splashLogo.SizeMode = PictureBoxSizeMode.Zoom;

            settingsBar.Name = "settingsBar";
            settingsBar.SetBounds(9, 453, 622, 45);
            settingsBar.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            settingsBar.ColumnCount = 3;
            settingsBar.RowCount = 1;
            for (int i = 0; i < 3; i++)
                settingsBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F / 3F));
            AddSettingsButton("graphicsDisplay", "Graphics & display", () => {
                graphicsDisplay.LoadOptions();
                graphicsDisplay.ShowDialog(this);
            });
            AddSettingsButton("classicFixes", "Classic fixes", () => {
                using (var dialog = new ProjectZekClassic.ClassicFixForm(Client.Root)) dialog.ShowDialog(this);
            });
            AddSettingsButton("clientFixes", "Client fixes", () => {
                using (var dialog = new ClientFixesForm()) dialog.ShowDialog(this);
            });
            Controls.Add(settingsBar);
            var notices = new ContextMenuStrip();
            notices.Items.Add("License notices", null, (s, e) => ShowLicenseNotices());
            ContextMenuStrip = splashLogo.ContextMenuStrip = notices;
            int fitHeight = Math.Max(436, Math.Min(ClientSize.Height, Screen.PrimaryScreen.WorkingArea.Height - 50));
            if (fitHeight < ClientSize.Height) ClientSize = new Size(640, fitHeight);
            FormClosing += (s, e) => {
                if (isPatching) {
                    cts.Cancel();
                    e.Cancel = true;
                    StatusLibrary.Log("Cancelling the update safely. Wait for it to finish before closing.");
                }
            };
            Disposed += (s, e) => graphicsDisplay.Dispose();
        }

        void AddSettingsButton(string name, string label, Action open) {
            var button = new Button { Name = name, Text = label, UseMnemonic = false, Dock = DockStyle.Fill };
            button.Click += (s, e) => { if (!isLoading && !isPatching) open(); };
            settingsBar.Controls.Add(button);
        }
        internal static void ShowLicenseNotices() {
            using(var window=new Form {Text="Project Zek - License notices",Width=760,Height=580,StartPosition=FormStartPosition.CenterScreen}) {
                var text=new TextBox {Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,Dock=DockStyle.Fill,WordWrap=false,
                    Text=System.Text.Encoding.UTF8.GetString(Client.EmbeddedBytes("ProjectZek.LicenseNotices"))};
                window.Controls.Add(text);window.ShowDialog();
            }
        }
        internal static string ResolveManifestUrl(string configured,string built) {
            string value=String.IsNullOrWhiteSpace(configured)?(built??"").Trim():configured.Trim();
            if(value.Length==0)return "";
            Uri uri;
            if(!Uri.TryCreate(value,UriKind.Absolute,out uri)||uri.Scheme!="https"||uri.UserInfo.Length!=0||
                !(uri.AbsolutePath.EndsWith(".yml",StringComparison.OrdinalIgnoreCase)||uri.AbsolutePath.EndsWith(".yaml",StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Set ManifestUrl to a direct HTTPS .yml or .yaml address in Project-Zek-Patcher.exe.config.");
            return value;
        }
        FileList ReadManifest() {
            string filename=OfflineReview?"filelist-review.yml":"filelist.yml";
            using(var reader=File.OpenText(Path.Combine(Client.Root,filename))) {
                var result=new DeserializerBuilder().WithNamingConvention(new CamelCaseNamingConvention()).Build().Deserialize<FileList>(reader);
                if(result==null||result.downloads==null||result.downloads.Count==0)throw new IOException("The patch manifest is empty.");
                var names=result.downloads.Select(x=>(x.name??"").Replace('\\','/')).ToArray();
                if(names.Any(x=>x.StartsWith("Zeal/",StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("This manifest uses the older Zeal/ layout. The server manifest must be updated for this client release before patching or playing.");
                if(names.Any(x=>new[]{"gequip5.s3d","global6_chr.s3d","bmpwad8.s3d","eqfeart7.pak","spellsnew.edd","spellsnew.eff"}.Contains(x,StringComparer.OrdinalIgnoreCase)))
                    throw new IOException("This patcher creates classic models, screens and effects locally. Remove those client asset files from the published download manifest.");
                var requiredNames = WineSupport.Active
                    ? new[] { "Zeal.asi", "eqgame.dll", "eqw.dll", "D3D8.dll" }
                    : new[] { "Zeal.asi", "eqgame.dll" };
                foreach(string required in requiredNames)
                    if(!names.Contains(required,StringComparer.OrdinalIgnoreCase))
                        throw new IOException("The manifest does not contain the complete current client release: "+required);
                return result;
            }
        }
        static bool IsOptionalUiFile(string name) {
            if (name == null || !name.Replace('\\','/').StartsWith("uifiles/", StringComparison.OrdinalIgnoreCase)) return false;
            // Validate the manifest entry without accessing the player's skin directories.
            PatchTransaction.ValidateRelativePath(name);
            return true;
        }
        void VerifyManifestBeforePlay() {
            if(ProjectZekClassic.ClassicFix.HasIncomplete(Client.Root))
                throw new IOException("A classic fix stopped during installation. Use Classic fixes > Restore before playing.");
            var transaction=new PatchTransaction(Client.Root);
            if(File.Exists(transaction.Marker))throw new IOException("An update stopped during installation. Restore its transaction backup before playing.");
            var manifest=ReadManifest();
            foreach(var entry in manifest.downloads) {
                if(IsOptionalUiFile(entry.name))continue;
                string path=transaction.Resolve(entry.name);
                if(ProjectZekClassic.MusicDefinitionAssets.IsOptionalMusicAsset(entry.name))continue;
                if(!File.Exists(path)||new FileInfo(path).Length!=entry.size||!String.Equals(PatchTransaction.Md5(path),entry.md5,StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Press Patch to repair this missing or mismatched file: "+entry.name);
            }
            foreach(var entry in manifest.deletes??new System.Collections.Generic.List<FileEntry>()) {
                if(IsOptionalUiFile(entry.name))continue;
                string path=transaction.Resolve(entry.name);
                if(ProjectZekClassic.MusicDefinitionAssets.IsOptionalMusicAsset(entry.name))continue;
                if(File.Exists(path))throw new IOException("Press Patch to finish removing an obsolete file: "+entry.name);
            }
        }
    }
}
