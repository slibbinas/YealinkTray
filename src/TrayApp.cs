// Dėklo programa: rodo, ar garsas ir mikrofonas eina per Yealink, ir perjungia garso įrenginių rinkinius.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace YealinkTray
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--ico")
            {
                Icons.WriteIco(args[1]);
                return 0;
            }
            bool created;
            using (new Mutex(true, "YealinkTray-vienas-egzempliorius", out created))
            {
                if (!created) return 0;
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                Application.Run(new TrayApp());
            }
            return 0;
        }
    }

    sealed class NotificationClient : IMMNotificationClient
    {
        readonly SynchronizationContext ui;
        readonly Action changed;

        public NotificationClient(SynchronizationContext ui, Action changed)
        {
            this.ui = ui;
            this.changed = changed;
        }

        void Notify() { ui.Post(delegate { changed(); }, null); }
        public void OnDeviceStateChanged(string id, int newState) { Notify(); }
        public void OnDeviceAdded(string id) { Notify(); }
        public void OnDeviceRemoved(string id) { Notify(); }
        public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, string id) { Notify(); }
        public void OnPropertyValueChanged(string id, PropertyKey key) { }
    }

    sealed class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunValue = "YealinkTray";

        readonly IMMDeviceEnumerator enumerator;
        readonly NotificationClient notifications;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer { Interval = 150 };
        readonly System.Windows.Forms.Timer batteryTimer = new System.Windows.Forms.Timer { Interval = 60000 };
        int? battery;
        readonly StatusPopup popup = new StatusPopup();
        List<Preset> presets = PresetStore.Load();
        PresetsForm presetsForm;
        Icon currentIcon;

        public TrayApp()
        {
            enumerator = CoreAudio.CreateEnumerator();
            debounce.Tick += delegate { debounce.Stop(); Refresh(); };
            notifications = new NotificationClient(SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext(),
                delegate { debounce.Stop(); debounce.Start(); });
            enumerator.RegisterEndpointNotificationCallback(notifications);

            tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += delegate { NextPreset(); };
            menu.Opening += delegate { BuildMenu(); };
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            batteryTimer.Tick += delegate { UpdateBattery(); };
            batteryTimer.Start();
            UpdateBattery();
        }

        static bool IsHeadset(AudioDevice d)
        {
            return d != null && (d.Name.IndexOf("Yealink", StringComparison.OrdinalIgnoreCase) >= 0
                || d.Name.IndexOf("BH71", StringComparison.OrdinalIgnoreCase) >= 0);
        }

        void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General) Refresh();
        }

        AudioDevice CurrentRender() { return CoreAudio.Default(enumerator, EDataFlow.Render, ERole.Console); }
        AudioDevice CurrentCapture() { return CoreAudio.Default(enumerator, EDataFlow.Capture, ERole.Console); }

        Preset ActivePreset(AudioDevice render, AudioDevice capture)
        {
            return presets.Find(p => p.Matches(render, capture));
        }

        void Refresh()
        {
            var render = CurrentRender();
            var capture = CurrentCapture();
            bool hsRender = IsHeadset(render), hsCapture = IsHeadset(capture);

            Bitmap bmp;
            int size = SystemInformation.SmallIconSize.Width;
            if (hsRender && hsCapture) bmp = Icons.Draw(Glyph.Headset, Icons.HeadsetColor, size);
            else if (hsRender || hsCapture) bmp = Icons.Draw(Glyph.Headset, Icons.MixedColor, size);
            else bmp = Icons.Draw(Glyph.Computer, Icons.ComputerColor, size);

            var old = currentIcon;
            currentIcon = Icons.ToIcon(bmp);
            bmp.Dispose();
            tray.Icon = currentIcon;
            Icons.Release(old);

            var active = ActivePreset(render, capture);
            SetTooltip((active != null ? active.Name + "\n" : "") + Status(render, capture));
        }

        string Status(AudioDevice render, AudioDevice capture)
        {
            return "Garsas: " + Short(render) + "\nMikrofonas: " + Short(capture)
                + (battery.HasValue ? "\nAusinės baterija: " + battery.Value + " %" : "");
        }

        // Po perjungimo - langelis su tuo pačiu turiniu kaip patarimo tekstas.
        void ShowStatus(string warning)
        {
            var render = CurrentRender();
            var capture = CurrentCapture();
            var active = ActivePreset(render, capture);
            popup.ShowText((active != null ? active.Name + "\n" : "")
                + (warning != null ? warning + "\n" : "") + Status(render, capture));
        }

        void UpdateBattery()
        {
            battery = Battery.ReadPercent();
            Refresh();
        }

        // Dvigubas paspaudimas: kitas rinkinys tarp pažymėtų „Dvigubu paspaudimu“.
        void NextPreset()
        {
            var cycle = presets.FindAll(p => p.Cycle);
            if (cycle.Count == 0)
            {
                tray.ShowBalloonTip(3000, "YealinkTray", "Nėra rinkinių dvigubam paspaudimui. Meniu → „Rinkiniai…“.", ToolTipIcon.Info);
                return;
            }
            int i = cycle.IndexOf(ActivePreset(CurrentRender(), CurrentCapture()));
            ApplyPreset(cycle[(i + 1) % cycle.Count]);
        }

        void ApplyPreset(Preset p)
        {
            var missing = new List<string>();
            if (p.RenderId != "" && !ApplyId(p.RenderId, EDataFlow.Render)) missing.Add("garsiakalbis");
            if (p.CaptureId != "" && !ApplyId(p.CaptureId, EDataFlow.Capture)) missing.Add("mikrofonas");
            Refresh();
            ShowStatus(missing.Count > 0 ? "Neprijungtas " + string.Join(" ir ", missing) + "." : null);
        }

        bool ApplyId(string id, EDataFlow flow)
        {
            var d = CoreAudio.ActiveDevices(enumerator, flow).Find(x => x.Id == id);
            return d != null && Apply(d);
        }

        bool Apply(AudioDevice d)
        {
            try
            {
                CoreAudio.SetDefault(d.Id);
                return true;
            }
            catch (Exception ex)
            {
                tray.ShowBalloonTip(4000, "YealinkTray", "Nepavyko perjungti į " + d.Name + ": " + ex.Message, ToolTipIcon.Error);
                return false;
            }
        }

        void BuildMenu()
        {
            menu.Items.Clear();
            var render = CurrentRender();
            var capture = CurrentCapture();
            var active = ActivePreset(render, capture);

            if (presets.Count == 0)
                menu.Items.Add(new ToolStripMenuItem("Rinkinių nėra") { Enabled = false });
            foreach (var p in presets)
            {
                var preset = p;
                var item = new ToolStripMenuItem(preset.Name, null, delegate { ApplyPreset(preset); }) { Checked = preset == active };
                if (preset == active) item.Font = new Font(item.Font, FontStyle.Bold);
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripMenuItem("Rinkiniai…", null, delegate { EditPresets(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(DeviceSubmenu("Garsiakalbis", EDataFlow.Render, render));
            menu.Items.Add(DeviceSubmenu("Mikrofonas", EDataFlow.Capture, capture));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Paleisti su Windows", null, delegate { SetAutostart(!AutostartEnabled()); }) { Checked = AutostartEnabled() });
            menu.Items.Add(new ToolStripMenuItem("Windows garso nustatymai", null, delegate { Process.Start("ms-settings:sound"); }));
            menu.Items.Add(new ToolStripMenuItem("Išeiti", null, delegate { Exit(); }));
        }

        ToolStripMenuItem DeviceSubmenu(string title, EDataFlow flow, AudioDevice current)
        {
            var sub = new ToolStripMenuItem(title);
            foreach (var d in CoreAudio.ActiveDevices(enumerator, flow))
            {
                var dev = d;
                sub.DropDownItems.Add(new ToolStripMenuItem(dev.Name, null, delegate { if (Apply(dev)) { Refresh(); ShowStatus(null); } })
                {
                    Checked = current != null && current.Id == dev.Id
                });
            }
            return sub;
        }

        void EditPresets()
        {
            if (presetsForm != null)
            {
                presetsForm.Activate();
                return;
            }
            using (presetsForm = new PresetsForm(enumerator, presets))
            {
                if (presetsForm.ShowDialog() == DialogResult.OK)
                {
                    presets = presetsForm.Result;
                    PresetStore.Save(presets);
                }
            }
            presetsForm = null;
            Refresh();
        }

        static string Short(AudioDevice d)
        {
            if (d == null) return "nėra";
            int open = d.Name.IndexOf('(');
            if (open > 0 && d.Name.EndsWith(")")) return d.Name.Substring(open + 1, d.Name.Length - open - 2);
            return d.Name;
        }

        // .NET Framework NotifyIcon.Text leidžia tik 63 ženklus, o Windows - 127.
        void SetTooltip(string text)
        {
            if (text.Length > 127) text = text.Substring(0, 127);
            var bf = BindingFlags.NonPublic | BindingFlags.Instance;
            var t = typeof(NotifyIcon);
            t.GetField("text", bf).SetValue(tray, text);
            if ((bool)t.GetField("added", bf).GetValue(tray))
                t.GetMethod("UpdateIcon", bf).Invoke(tray, new object[] { true });
        }

        static bool AutostartEnabled()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && k.GetValue(RunValue) != null;
        }

        static void SetAutostart(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunValue, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(RunValue, false);
            }
        }

        void Exit()
        {
            SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            enumerator.UnregisterEndpointNotificationCallback(notifications);
            tray.Visible = false;
            tray.Dispose();
            popup.Dispose();
            Icons.Release(currentIcon);
            ExitThread();
        }
    }
}
