using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ProjectZekDisplay;

namespace EQEmu_Patcher
{
    internal sealed class GraphicsDisplayForm : Form
    {
        readonly ComboBox qualityChoice = new ComboBox(), graphicsChoice = new ComboBox();
        readonly ComboBox resolutionChoice = new ComboBox(), frameChoice = new ComboBox();
        readonly Button applyQuality = new Button();
        readonly Label hint = new Label();
        readonly string[] rendererModes = WineSupport.Active
            ? new[] { "d3d11", WineSupport.OpenGL, "keep" }
            : new[] { "d3d11", "d3d12", "d3d12-quality", "keep" };
        readonly string[] frameModes = { "keep", "60", "120", "144", "240", "300", "0" };
        bool loading;
        string displayDevice;

        GraphicsPreset Preset { get { return qualityChoice.SelectedItem as GraphicsPreset; } }

        internal GraphicsDisplayForm()
        {
            Text = "Graphics & display";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(508, 330);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = MaximizeBox = false;
            ShowInTaskbar = false;

            AddChoice("Quality preset", "qualityChoice", qualityChoice, 20);
            qualityChoice.Items.Add("Use existing renderer settings");
            qualityChoice.Items.AddRange(GraphicsPreset.Choices);
            AddChoice("Renderer", "graphicsChoice", graphicsChoice, 62);
            graphicsChoice.Items.AddRange(WineSupport.Active
                ? new[] { "DirectX 11 (DXVK via Lutris)", "WineD3D (OpenGL fallback)", "Keep current renderer" }
                : new[] { "Standard (DirectX 11)", "DirectX 12", "DirectX 12 Quality", "Keep current renderer" });
            AddChoice("Resolution", "resolutionChoice", resolutionChoice, 104);
            AddChoice("Frame limit", "frameChoice", frameChoice, 146);
            frameChoice.Items.AddRange(new[] { "Keep current limit", "60 FPS", "120 FPS", "144 FPS", "240 FPS", "300 FPS", "Unlimited" });

            hint.SetBounds(18, 192, 472, 62);
            hint.Name = "displayHint";
            applyQuality.Name = "applyQuality";
            applyQuality.Text = "Apply preset";
            applyQuality.SetBounds(18, 274, 140, 34);
            applyQuality.Enabled = false;
            applyQuality.Click += (s, e) => Run(() => {
                Client.ApplyGraphicsPreset(WineSupport.WrapperMode(rendererModes[graphicsChoice.SelectedIndex]), Preset);
                hint.Text = Preset.Name + " preset saved. Start EverQuest to see the changes.";
            });
            var reset = new Button { Name = "displayRepair", Text = "Reset display" };
            reset.SetBounds(168, 274, 130, 34);
            reset.Click += (s, e) => Run(ResetDisplay);
            var done = new Button { Text = "Done", DialogResult = DialogResult.OK };
            done.SetBounds(389, 274, 101, 34);
            CancelButton = done;
            Controls.AddRange(new Control[] { hint, applyQuality, reset, done });

            qualityChoice.SelectedIndexChanged += (s, e) => {
                DescribeQuality();
                Save(settings => settings.QualityPreset = Preset == null ? "keep" : Preset.Id);
            };
            graphicsChoice.SelectedIndexChanged += (s, e) =>
                Save(settings => settings.GraphicsMode = rendererModes[graphicsChoice.SelectedIndex]);
            frameChoice.SelectedIndexChanged += (s, e) =>
                Save(settings => settings.FrameLimit = frameModes[frameChoice.SelectedIndex]);
            resolutionChoice.SelectedIndexChanged += (s, e) =>
                Save(settings => settings.DisplayResolution = ((ResolutionChoice)resolutionChoice.SelectedItem).Value);
        }

        void AddChoice(string label, string name, ComboBox box, int top)
        {
            var caption = new Label { Text = label, TextAlign = ContentAlignment.MiddleLeft };
            caption.SetBounds(18, top, 105, 28);
            box.Name = name;
            box.AccessibleName = label;
            box.DropDownStyle = ComboBoxStyle.DropDownList;
            box.SetBounds(128, top + 3, 362, 26);
            Controls.AddRange(new Control[] { caption, box });
        }

        void DescribeQuality()
        {
            var preset = Preset;
            applyQuality.Enabled = preset != null;
            if (preset == null) {
                hint.Text = "Play uses your saved renderer, resolution and frame limit. Choose a quality preset to set texture memory and effects.";
                return;
            }
            string filter = preset.Filtering == "bilinear" ? "Bilinear filtering" : preset.Filtering + "x anisotropic filtering";
            string smoothing = preset.Antialiasing == "off" ? "MSAA off" : preset.Antialiasing + " MSAA";
            hint.Text = filter + ", " + smoothing + ". " + (preset.Intensity == 0 ? "Enhanced graphics off." :
                "Enhanced intensity " + preset.Intensity + "%, bloom " + preset.Bloom + "%.") +
                Environment.NewLine + "Apply preset saves graphics now. Resolution and frame limit apply on Play.";
        }

        internal void LoadOptions()
        {
            var settings = IniLibrary.instance;
            loading = true;
            try {
                graphicsChoice.SelectedIndex = Math.Max(0, Array.IndexOf(rendererModes, settings.GraphicsMode));
                frameChoice.SelectedIndex = Math.Max(0, Array.IndexOf(frameModes, settings.FrameLimit));
                qualityChoice.SelectedIndex = 1 + Array.FindIndex(GraphicsPreset.Choices,
                    option => String.Equals(option.Id, settings.QualityPreset, StringComparison.OrdinalIgnoreCase));
                PopulateResolutions(settings.DisplayResolution);
                DescribeQuality();
            } finally { loading = false; }
        }

        void PopulateResolutions(string saved)
        {
            resolutionChoice.Items.Clear();
            try {
                displayDevice = Screen.PrimaryScreen.DeviceName;
                int? width, height;
                Client.ReadResolution(out width, out height);
                var api = new WindowsDisplayApi();
                resolutionChoice.Items.AddRange(DisplayPolicy.Resolutions(api.Current(displayDevice),
                    api.Modes(displayDevice).ToArray(), width, height));
            } catch (Exception) {
                resolutionChoice.Items.Add(new ResolutionChoice("keep", "Keep current resolution"));
            }
            int index = resolutionChoice.Items.Cast<ResolutionChoice>().ToList().FindIndex(option => option.Value == saved);
            resolutionChoice.SelectedIndex = Math.Max(0, index);
        }

        void Save(Action<IniLibrary> change)
        {
            if (loading || IniLibrary.instance == null) return;
            Run(() => {
                change(IniLibrary.instance);
                IniLibrary.Save();
            });
        }

        void ResetDisplay()
        {
            Client.Prepare("d3d11", true);
            var settings = IniLibrary.instance;
            settings.GraphicsMode = "d3d11";
            settings.QualityPreset = settings.DisplayResolution = "keep";
            IniLibrary.Save();
            LoadOptions();
            hint.Text = "Display reset to the standard renderer at 1024 x 768.";
        }

        internal void LaunchClient()
        {
            var resolution = (ResolutionChoice)resolutionChoice.SelectedItem;
            int? width = resolution.Width, height = resolution.Height;
            if (resolution.Value == "desktop") {
                var desktop = new WindowsDisplayApi().Current(displayDevice);
                width = (int)desktop.Width;
                height = (int)desktop.Height;
            }
            string frames = frameModes[frameChoice.SelectedIndex];
            Client.Launch(rendererModes[graphicsChoice.SelectedIndex], frames == "keep" ? (int?)null : Int32.Parse(frames),
                          width, height, displayDevice, Preset);
        }

        void Run(Action action)
        {
            try { action(); }
            catch (Exception error) { hint.Text = error.Message; }
        }
    }
}
