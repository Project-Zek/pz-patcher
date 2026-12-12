using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ProjectZekClassic;

namespace EQEmu_Patcher
{
    internal sealed class ClientFixesForm : Form
    {
        readonly TextBox status = new TextBox();

        internal ClientFixesForm()
        {
            Text = "Client fixes";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(552, 405);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;

            Controls.Add(new Label { Text = "Client folder", Left = 18, Top = 14, AutoSize = true });
            var folder = new TextBox { ReadOnly = true, Text = Client.Root, AccessibleName = "Client folder" };
            folder.SetBounds(18, 35, 516, 25);
            Controls.Add(folder);
            AddAction("checkClient", "Check client setup", 78, "Check the files and runtime needed to start EverQuest.", CheckSetup);
            AddAction("repairStartup", "Repair game sound", 130, "Enable sound in eqclient.ini so Zeal can load.", () => {
                status.Text = Client.RepairStartupSettings()
                    ? "Game sound enabled. Your previous eqclient.ini is in LaunchSupport\\backups."
                    : "Game sound is already enabled.";
            });
            if (WineSupport.Active) {
                AddAction("wineHelp", "Linux help", 182, "Troubleshoot missing libraries or a black screen in Lutris.", () => {
                    status.Text = WineSupport.RuntimeHelp + Environment.NewLine +
                        "Black screen? Choose WineD3D and Low in Graphics & display. If needed, turn off DXVK in Lutris runner options.";
                });
                AddAction("wineDetails", "Show file hashes", 234, "Compare the four client files with the Windows release.", () => {
                    status.Text = WineSupport.ClientDetails();
                });
            } else {
                AddAction("runtimeInstall", "Install Microsoft runtime", 182, "Open Microsoft's download for the x86 Visual C++ runtime.", () => {
                    Client.Runtime();
                    status.Text = "Run the downloaded Microsoft installer, then choose Check client setup.";
                });
                AddAction("defenderOptions", "Defender options...", 234, "Review optional Microsoft Defender settings for this client folder.", () => {
                    using (var dialog = new DefenderForm(ClassicFix.ClientRoot(Client.Root))) dialog.ShowDialog(this);
                });
            }
            status.Name = "clientStatus";
            status.AccessibleName = "Client setup results";
            status.SetBounds(18, 292, 516, 91);
            status.Multiline = status.ReadOnly = true;
            status.ScrollBars = ScrollBars.Vertical;
            Controls.Add(status);
            CheckSetup();
        }

        void AddAction(string name, string title, int top, string description, Action action)
        {
            var button = new Button { Name = name, Text = title };
            button.SetBounds(18, top, 184, 37);
            button.Click += (s, e) => {
                try { action(); }
                catch (Exception error) { status.Text = error.Message; }
            };
            var label = new Label { Text = description, TextAlign = ContentAlignment.MiddleLeft };
            label.SetBounds(216, top - 1, 318, 42);
            Controls.AddRange(new Control[] { button, label });
        }

        void CheckSetup()
        {
            string files;
            try {
                Client.Verify();
                string marker = new PatchTransaction(Client.Root).Marker;
                files = File.Exists(marker) ? "A patch was interrupted. Restore its transaction backup before patching or playing." : "Required client files are present.";
            } catch (Exception error) { files = error.Message; }
            if (WineSupport.Active) {
                status.Text = files + Environment.NewLine +
                    (Client.HasRuntime() ? "Wine detected. The x86 runtime files are present." : WineSupport.RuntimeHelp);
                return;
            }
            status.Text = files + Environment.NewLine +
                (Client.HasRuntime() ? "Microsoft x86 runtime files are present." : "The Microsoft x86 runtime is missing. Choose Install Microsoft runtime.");
        }
    }
}
