// About window: name, version, what the app does, author and the project link.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("YealinkTray")]
[assembly: AssemblyProduct("YealinkTray")]
[assembly: AssemblyCompany("TinyOwl Labs")]
[assembly: AssemblyCopyright("© 2026 TinyOwl Labs")]
[assembly: AssemblyVersion("1.0.2.0")]
[assembly: AssemblyFileVersion("1.0.2.0")]

namespace YealinkTray
{
    sealed class AboutForm : Form
    {
        const string ProjectUrl = "https://github.com/slibbinas/YealinkTray";

        public static string Version
        {
            get { return typeof(AboutForm).Assembly.GetName().Version.ToString(3); }
        }

        public AboutForm()
        {
            float k = DeviceDpi / 96f;
            Func<int, int> S = v => (int)Math.Round(v * k);

            Text = "About YealinkTray";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(0xF3, 0xF3, 0xF3);
            Font = new Font("Segoe UI", 10f);
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(S(24), S(20), S(24), S(16));

            var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, Margin = new Padding(0), Location = new Point(S(24), S(20)) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var logo = new PictureBox
            {
                Image = Icons.Draw(Glyph.MonoHeadset, Icons.Palette[0].Color, S(56)),
                SizeMode = PictureBoxSizeMode.AutoSize,
                BackColor = Color.FromArgb(32, 32, 32),
                Padding = new Padding(S(8)),
                Margin = new Padding(0, S(4), S(20), 0)
            };
            layout.Controls.Add(logo, 0, 0);
            layout.SetRowSpan(logo, 5);

            layout.Controls.Add(new Label { Text = "YealinkTray", AutoSize = true, Font = new Font("Segoe UI Semibold", 16f), Margin = new Padding(0) }, 1, 0);
            layout.Controls.Add(new Label { Text = "Version " + Version, AutoSize = true, ForeColor = Color.FromArgb(0x5F, 0x5F, 0x5F), Margin = new Padding(0, 0, 0, S(12)) }, 1, 1);
            layout.Controls.Add(new Label
            {
                Text = "Switches audio presets (output + microphone) from the tray\nand shows the Yealink BT51 headset battery.",
                AutoSize = true,
                Margin = new Padding(0, 0, 0, S(12))
            }, 1, 2);
            layout.Controls.Add(new Label { Text = "© 2026 TinyOwl Labs", AutoSize = true, Margin = new Padding(0, 0, 0, S(4)) }, 1, 3);

            var link = new LinkLabel { Text = ProjectUrl, AutoSize = true, Margin = new Padding(0, 0, 0, S(16)) };
            link.LinkClicked += delegate { Process.Start(ProjectUrl); };
            layout.Controls.Add(link, 1, 4);

            var ok = new Button
            {
                Text = "OK",
                DialogResult = DialogResult.OK,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(0x00, 0x67, 0xC0),
                ForeColor = Color.White,
                Size = new Size(S(96), S(34)),
                Anchor = AnchorStyles.Right,
                Margin = new Padding(0)
            };
            ok.FlatAppearance.BorderSize = 0;
            layout.Controls.Add(ok, 1, 5);
            AcceptButton = ok;
            CancelButton = ok;

            Controls.Add(layout);
        }
    }
}
