// Status popup after a switch: looks like the tray tooltip, which Windows does not let an app open itself.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace YealinkTray
{
    sealed class StatusPopup : Form
    {
        const int WS_EX_TOPMOST = 0x8, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, CS_DROPSHADOW = 0x20000;
        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        readonly Label label = new Label { AutoSize = true, Font = new Font("Segoe UI", 9f), Margin = new Padding(0) };
        readonly Timer hideTimer = new Timer { Interval = 4000 };
        readonly float k;

        public StatusPopup()
        {
            using (var g = CreateGraphics()) k = g.DpiX / 96f;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            // Padding only offsets docked controls, so the label is placed inside it by hand.
            Padding = new Padding(S(9), S(6), S(9), S(7));
            label.Location = new Point(Padding.Left, Padding.Top);
            Controls.Add(label);
            hideTimer.Tick += delegate { hideTimer.Stop(); Hide(); };
            Click += delegate { Hide(); };
            label.Click += delegate { Hide(); };
        }

        int S(float px) { return (int)Math.Round(px * k); }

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

        // Shows the text above the mouse pointer (where the tray icon is), in the system light or dark theme.
        public void ShowText(string text)
        {
            bool light = SystemLight();
            BackColor = light ? Color.FromArgb(249, 249, 249) : Color.FromArgb(43, 43, 43);
            label.ForeColor = light ? Color.FromArgb(26, 26, 26) : Color.FromArgb(242, 242, 242);
            label.Text = text;
            if (!IsHandleCreated) CreateHandle();
            PerformLayout();

            var cursor = Cursor.Position;
            var area = Screen.FromPoint(cursor).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(cursor.X - Width / 2, area.Right - Width));
            int y = cursor.Y - Height - S(18);
            if (y < area.Top) y = cursor.Y + S(22);
            Location = new Point(x, Math.Min(y, area.Bottom - Height));

            if (!Visible) Show();
            hideTimer.Stop();
            hideTimer.Start();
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
