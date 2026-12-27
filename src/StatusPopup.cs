// Status popup after a switch: one card for the output and one for the microphone, each with the device it goes
// through. During the sound check the card color shows the result, and a meter shows the microphone level.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace YealinkTray
{
    sealed class StatusPopup : Form
    {
        const int WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, CS_DROPSHADOW = 0x20000;
        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;
        const string OutputIcon = "\uE767", MicrophoneIcon = "\uE720";
        const int Bars = 14;
        const double MeterFloorDb = -60, MeterTopDb = -10;
        const TextFormatFlags TextFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine
            | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        enum Tone { Idle, Active, Good, Bad }

        readonly Font small = new Font("Segoe UI", 9f);
        readonly Font messageFont = new Font("Segoe UI Semibold", 11f);
        readonly Font useFont = new Font("Segoe UI", 15f, FontStyle.Bold);
        readonly Font deviceFont = new Font("Segoe UI", 13f, FontStyle.Bold);
        readonly Font bigIcons = IconFont(28f);
        readonly Font smallIcons = IconFont(13f);
        readonly Timer hideTimer = new Timer();
        readonly float k;
        AudioDevice output, microphone;
        Tone outputTone, microphoneTone, messageTone;
        string title, battery, message;
        bool checking, light;
        int litBars;

        public StatusPopup()
        {
            using (var g = CreateGraphics()) k = g.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            hideTimer.Tick += delegate { Hide(); };
            Click += delegate { Hide(); };
        }

        int S(float px) { return (int)Math.Round(px * k); }

        // Windows 11 has Segoe Fluent Icons, Windows 10 the older font with the same icon codes.
        static Font IconFont(float size)
        {
            var fluent = new Font("Segoe Fluent Icons", size);
            if (fluent.Name == "Segoe Fluent Icons") return fluent;
            fluent.Dispose();
            return new Font("Segoe MDL2 Assets", size);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
                cp.ClassStyle |= CS_DROPSHADOW;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = DWMWCP_ROUND;
            DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
        }

        // Shows the devices above the mouse pointer (where the tray icon is), in the system light or dark theme.
        // Title, warning, devices and battery may be null. With check, the popup stays open until ShowCheck brings the result.
        public void ShowStatus(string title, string warning, AudioDevice output, AudioDevice microphone, string battery, bool headsetOff, bool check)
        {
            this.title = title;
            this.output = output;
            this.microphone = microphone;
            this.battery = battery;
            checking = check;
            message = check ? "Playing a beep…" : warning;
            messageTone = check ? Tone.Active : Tone.Bad;
            outputTone = check ? Tone.Active : headsetOff && AudioDevice.IsYealink(output) ? Tone.Bad : Tone.Idle;
            microphoneTone = headsetOff && AudioDevice.IsYealink(microphone) ? Tone.Bad : Tone.Idle;
            litBars = 0;
            light = SystemLight();
            BackColor = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(43, 43, 43);
            Place();
            Invalidate();
            if (!Visible) Show();
            if (check) hideTimer.Stop();
            else HideAfter(4000);
        }

        public void ShowCheck(CheckStep step, bool played, double db)
        {
            outputTone = played ? Tone.Good : Tone.Bad;
            litBars = 0;
            switch (step)
            {
                case CheckStep.Listening:
                    message = "Say something…";
                    microphoneTone = Tone.Active;
                    litBars = (int)Math.Round(Bars * Math.Max(0, Math.Min(1, (db - MeterFloorDb) / (MeterTopDb - MeterFloorDb))));
                    break;
                case CheckStep.Heard:
                    message = "I hear you";
                    microphoneTone = Tone.Good;
                    litBars = Bars;
                    HideAfter(2500);
                    break;
                default:
                    message = step == CheckStep.Silent ? "No sound from the microphone" : "Could not open the microphone";
                    microphoneTone = Tone.Bad;
                    HideAfter(4000);
                    break;
            }
            messageTone = microphoneTone;
            Invalidate();
        }

        void HideAfter(int ms)
        {
            hideTimer.Stop();
            hideTimer.Interval = ms;
            hideTimer.Start();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible) hideTimer.Stop();
            base.OnVisibleChanged(e);
        }

        int CardHeight { get { return S(66); } }

        void Place()
        {
            int width = S(400), height = S(38) + CardHeight * 2 + S(8) + S(14);
            if (message != null) height += S(30);
            if (checking) height += S(14);

            var cursor = Cursor.Position;
            var area = Screen.FromPoint(cursor).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(cursor.X - width / 2, area.Right - width));
            int y = cursor.Y - height - S(18);
            if (y < area.Top) y = cursor.Y + S(22);
            Bounds = new Rectangle(x, Math.Min(y, area.Bottom - height), width, height);
        }

        Color TextColor { get { return light ? Color.FromArgb(26, 26, 26) : Color.FromArgb(242, 242, 242); } }
        Color MutedColor { get { return light ? Color.FromArgb(85, 85, 85) : Color.FromArgb(190, 190, 190); } }

        Color Strong(Tone tone)
        {
            switch (tone)
            {
                case Tone.Active: return light ? Color.FromArgb(0, 103, 192) : Color.FromArgb(96, 205, 255);
                case Tone.Good: return light ? Color.FromArgb(16, 124, 16) : Color.FromArgb(108, 203, 95);
                case Tone.Bad: return light ? Color.FromArgb(170, 84, 0) : Color.FromArgb(255, 170, 90);
                default: return light ? Color.FromArgb(214, 214, 214) : Color.FromArgb(85, 85, 85);
            }
        }

        Color Fill(Tone tone)
        {
            switch (tone)
            {
                case Tone.Active: return light ? Color.FromArgb(234, 243, 252) : Color.FromArgb(32, 50, 66);
                case Tone.Good: return light ? Color.FromArgb(238, 248, 238) : Color.FromArgb(34, 54, 34);
                case Tone.Bad: return light ? Color.FromArgb(253, 241, 230) : Color.FromArgb(66, 48, 30);
                default: return light ? Color.White : Color.FromArgb(52, 52, 52);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int left = S(14), width = ClientSize.Width - S(28), y = S(10);
            int batteryWidth = battery == null ? 0 : TextRenderer.MeasureText(battery, small).Width;
            Write(g, title, small, new Rectangle(left, y, width - batteryWidth - S(8), S(20)), MutedColor, TextFormatFlags.Left);
            Write(g, battery, small, new Rectangle(left + width - batteryWidth, y, batteryWidth, S(20)), MutedColor, TextFormatFlags.Right);
            y = S(38);
            DrawCard(g, new Rectangle(left, y, width, CardHeight), OutputIcon, "Output", output, outputTone);
            y += CardHeight + S(8);
            DrawCard(g, new Rectangle(left, y, width, CardHeight), MicrophoneIcon, "Microphone", microphone, microphoneTone);
            y += CardHeight + S(8);
            Write(g, message, messageFont, new Rectangle(left, y, width, S(24)), Strong(messageTone), TextFormatFlags.HorizontalCenter);
            if (!checking) return;

            y += S(29);
            g.SmoothingMode = SmoothingMode.None;
            float gap = S(3), bar = (width - gap * (Bars - 1)) / Bars;
            using (var on = new SolidBrush(Strong(Tone.Good)))
            using (var off = new SolidBrush(Strong(Tone.Idle)))
                for (int i = 0; i < Bars; i++)
                    g.FillRectangle(i < litBars ? on : off, left + i * (bar + gap), y, bar, S(7));
        }

        void DrawCard(Graphics g, Rectangle r, string icon, string use, AudioDevice device, Tone tone)
        {
            using (var path = RoundRect(r, S(8)))
            using (var fill = new SolidBrush(Fill(tone)))
            using (var pen = new Pen(Strong(tone), S(2)))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            Write(g, icon, bigIcons, new Rectangle(r.X + S(12), r.Y, S(46), r.Height), TextColor, TextFormatFlags.HorizontalCenter);
            int split = r.Right - S(162);
            Write(g, use, useFont, new Rectangle(r.X + S(68), r.Y, split - r.X - S(72), r.Height), TextColor, TextFormatFlags.Left);
            using (var pen = new Pen(light ? Color.FromArgb(196, 196, 196) : Color.FromArgb(110, 110, 110)))
                g.DrawLine(pen, split, r.Y + S(9), split, r.Bottom - S(9));
            int x = split + S(12), right = r.Right - S(8);
            Write(g, device == null ? null : device.Icon, smallIcons, new Rectangle(x, r.Y + S(10), S(22), S(26)), TextColor, TextFormatFlags.Left);
            Write(g, device == null ? "None" : device.Kind, deviceFont, new Rectangle(x + S(26), r.Y + S(9), right - x - S(26), S(26)), TextColor, TextFormatFlags.Left);
            Write(g, device == null ? null : device.Model, small, new Rectangle(x, r.Y + S(37), right - x, S(18)), MutedColor, TextFormatFlags.Left);
        }

        static void Write(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags align)
        {
            if (text != null) TextRenderer.DrawText(g, text, font, r, color, TextFlags | align);
        }

        static GraphicsPath RoundRect(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        static bool SystemLight()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
            {
                object v = key == null ? null : key.GetValue("SystemUsesLightTheme");
                return v is int && (int)v != 0;
            }
        }
    }
}
