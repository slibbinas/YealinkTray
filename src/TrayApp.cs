// Tray app: switches audio presets (output + microphone) and shows the active preset's icon and the headset battery.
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
            using (new Mutex(true, "YealinkTray-single-instance", out created))
            {
                if (!created) return 0;
                SetProcessDPIAware();
                Application.EnableVisualStyles();
                // GDI text (TextRenderer) like native Windows controls; the GDI+ default spaces words unevenly.
                Application.SetCompatibleTextRenderingDefault(false);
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
        readonly SynchronizationContext ui;
        readonly NotificationClient notifications;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly System.Windows.Forms.Timer debounce = new System.Windows.Forms.Timer { Interval = 150 };
        const int BatteryMs = 60000, BatteryRetryMs = 5000;
        readonly System.Windows.Forms.Timer batteryTimer = new System.Windows.Forms.Timer { Interval = BatteryMs };
        HeadsetStatus headset = HeadsetStatus.Unknown;
        bool batteryBusy, batteryAgain;
        Action afterBattery;
        readonly StatusPopup popup = new StatusPopup();
        List<Preset> presets = PresetStore.Load();
        SoundCheck check;
        PresetsForm presetsForm;
        AboutForm aboutForm;
        Icon currentIcon;

        public TrayApp()
        {
            enumerator = CoreAudio.CreateEnumerator();
            debounce.Tick += delegate { debounce.Stop(); Refresh(); UpdateBattery(); };
            ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            notifications = new NotificationClient(ui,
                delegate { debounce.Stop(); debounce.Start(); });
            enumerator.RegisterEndpointNotificationCallback(notifications);

            tray = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
            tray.DoubleClick += delegate { NextPreset(); };
            menu.Opening += delegate { BuildMenu(); };
            popup.VisibleChanged += delegate { if (!popup.Visible) CancelCheck(); };
            SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
            batteryTimer.Tick += delegate { UpdateBattery(); };
            Refresh();
            UpdateBattery();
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

        void RelinkPresets()
        {
            var renders = CoreAudio.KnownDevices(enumerator, EDataFlow.Render);
            var captures = CoreAudio.KnownDevices(enumerator, EDataFlow.Capture);
            bool changed = false;
            foreach (var p in presets) changed |= p.Relink(renders, captures);
            if (changed) PresetStore.Save(presets);
        }

        void Refresh()
        {
            RelinkPresets();
            var render = CurrentRender();
            var capture = CurrentCapture();
            var active = ActivePreset(render, capture);

            // The active preset's icon, gray while its headset is off; a gray speaker when the devices match no preset.
            int size = SystemInformation.SmallIconSize.Width;
            var bmp = active != null
                ? Icons.Draw(active.Icon, HeadsetOff(render, capture) ? Icons.NeutralColor : Icons.ColorByName(active.Color).Color, size)
                : Icons.Draw(Glyph.Speaker, Icons.NeutralColor, size);

            var old = currentIcon;
            currentIcon = Icons.ToIcon(bmp);
            bmp.Dispose();
            tray.Icon = currentIcon;
            Icons.Release(old);

            SetTooltip((active != null ? active.Name + "\n" : "") + "Output: " + Short(render) + "\nMicrophone: " + Short(capture)
                + (HeadsetOff(render, capture) ? "\nHeadset is off"
                    : HeadsetInUse(render, capture) && headset.Percent.HasValue ? "\nHeadset battery: " + headset.Percent + "%" : ""));
        }

        // The headset state is shown only while the output or the microphone goes through the Yealink headset.
        static bool HeadsetInUse(AudioDevice render, AudioDevice capture)
        {
            return AudioDevice.IsYealink(render) || AudioDevice.IsYealink(capture);
        }

        bool HeadsetOff(AudioDevice render, AudioDevice capture)
        {
            return headset == HeadsetStatus.Off && HeadsetInUse(render, capture);
        }

        // After a switch: a popup with the devices, then the sound check. With the headset in use, first asks
        // whether it is on.
        void ShowStatus(string warning)
        {
            CancelCheck();
            afterBattery = null;
            if (HeadsetInUse(CurrentRender(), CurrentCapture()))
            {
                afterBattery = delegate { ShowPopup(warning); };
                UpdateBattery();
            }
            else ShowPopup(warning);
        }

        void ShowPopup(string warning)
        {
            var render = CurrentRender();
            var capture = CurrentCapture();
            var active = ActivePreset(render, capture);
            bool off = HeadsetOff(render, capture);
            if (off && warning == null) warning = "Headset is off";
            // With a device missing, the beep would come from a device the preset does not name.
            bool checking = PresetStore.SoundCheck && warning == null && render != null && capture != null;
            popup.ShowStatus(active != null ? active.Name : null, warning, render, capture,
                HeadsetInUse(render, capture) && headset.Percent.HasValue ? "Battery " + headset.Percent + "%" : null, off, checking);
            if (checking) check = new SoundCheck(render.Id, capture.Id, OnCheck);
        }

        // Comes from the check's thread; a step of an already cancelled check is dropped.
        void OnCheck(SoundCheck sender, CheckStep step, bool played, double db)
        {
            ui.Post(delegate { if (sender == check) popup.ShowCheck(step, played, db); }, null);
        }

        void CancelCheck()
        {
            if (check != null) check.Cancel();
            check = null;
        }

        // Every minute, and right after the audio devices change. While the headset is in use but does not answer
        // (switched off, or still connecting to the dongle), every few seconds.
        void UpdateBattery()
        {
            if (batteryBusy)
            {
                batteryAgain = true;
                return;
            }
            batteryBusy = true;
            batteryTimer.Stop();
            // The headset can take a second to answer, or not answer at all.
            ThreadPool.QueueUserWorkItem(delegate
            {
                var status = Battery.Read();
                ui.Post(delegate
                {
                    batteryBusy = false;
                    headset = status;
                    Refresh();
                    batteryTimer.Interval = !status.Percent.HasValue && HeadsetInUse(CurrentRender(), CurrentCapture()) ? BatteryRetryMs : BatteryMs;
                    batteryTimer.Start();
                    var show = afterBattery;
                    afterBattery = null;
                    if (show != null) show();
                    if (!batteryAgain) return;
                    batteryAgain = false;
                    UpdateBattery();
                }, null);
            });
        }

        // Double-click: next preset among those marked "Double-click cycle".
        void NextPreset()
        {
            var cycle = presets.FindAll(p => p.Cycle);
            if (cycle.Count == 0)
            {
                tray.ShowBalloonTip(3000, "YealinkTray", "No presets in the double-click cycle. Open Presets… from the menu.", ToolTipIcon.Info);
                return;
            }
            int i = cycle.IndexOf(ActivePreset(CurrentRender(), CurrentCapture()));
            ApplyPreset(cycle[(i + 1) % cycle.Count]);
        }

        void ApplyPreset(Preset p)
        {
            var missing = new List<string>();
            if (p.RenderId != "" && !ApplyId(p.RenderId, EDataFlow.Render)) missing.Add("output");
            if (p.CaptureId != "" && !ApplyId(p.CaptureId, EDataFlow.Capture)) missing.Add("microphone");
            Refresh();
            ShowStatus(missing.Count > 0 ? "Not connected: " + string.Join(" and ", missing) + "." : null);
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
                tray.ShowBalloonTip(4000, "YealinkTray", "Could not switch to " + d.Name + ": " + ex.Message, ToolTipIcon.Error);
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
                menu.Items.Add(new ToolStripMenuItem("No presets") { Enabled = false });
            foreach (var p in presets)
            {
                var preset = p;
                var item = new ToolStripMenuItem(preset.Name, null, delegate { ApplyPreset(preset); }) { Checked = preset == active };
                if (preset == active) item.Font = new Font(item.Font, FontStyle.Bold);
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripMenuItem("Presets…", null, delegate { EditPresets(); }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(DeviceSubmenu("Output", EDataFlow.Render, render));
            menu.Items.Add(DeviceSubmenu("Microphone", EDataFlow.Capture, capture));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Start with Windows", null, delegate { SetAutostart(!AutostartEnabled()); }) { Checked = AutostartEnabled() });
            menu.Items.Add(new ToolStripMenuItem("Sound check after switching", null, delegate { ToggleSoundCheck(); }) { Checked = PresetStore.SoundCheck });
            menu.Items.Add(new ToolStripMenuItem("Windows sound settings", null, delegate { Process.Start("ms-settings:sound"); }));
            menu.Items.Add(new ToolStripMenuItem("About YealinkTray", null, delegate { ShowAbout(); }));
            menu.Items.Add(new ToolStripMenuItem("Exit", null, delegate { Exit(); }));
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

        void ToggleSoundCheck()
        {
            PresetStore.SoundCheck = !PresetStore.SoundCheck;
            PresetStore.Save(presets);
        }

        void ShowAbout()
        {
            if (aboutForm != null)
            {
                aboutForm.Activate();
                return;
            }
            using (aboutForm = new AboutForm()) aboutForm.ShowDialog();
            aboutForm = null;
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

        static string Short(AudioDevice d) { return d == null ? "none" : d.ShortName; }

        // .NET Framework limits NotifyIcon.Text to 63 characters; Windows allows 127.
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
            CancelCheck();
            popup.Dispose();
            Icons.Release(currentIcon);
            ExitThread();
        }
    }
}
