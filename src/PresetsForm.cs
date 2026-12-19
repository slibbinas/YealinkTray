// Presets window: each preset is a card with a name, output, microphone and the double-click cycle checkbox.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace YealinkTray
{
    sealed class DeviceChoice
    {
        public string Id;
        public string Name = "";
        public string Label;
        public override string ToString() { return Label; }
    }

    sealed class PresetsForm : Form
    {
        static readonly Color PageColor = Color.FromArgb(243, 243, 243);
        static readonly Color CardColor = Color.White;
        static readonly Color BorderColor = Color.FromArgb(225, 225, 225);
        static readonly Color AccentColor = Color.FromArgb(0, 103, 192);
        static readonly Color MutedColor = Color.FromArgb(96, 96, 96);
        const string IconFont = "Segoe MDL2 Assets";

        sealed class Card
        {
            public TableLayoutPanel Panel;
            public TextBox Name;
            public ComboBox Render, Capture, Glyph, Tint;
            public CheckBox Cycle;
        }

        readonly float k;
        readonly List<DeviceChoice> renderChoices, captureChoices;
        readonly FlowLayoutPanel list;
        readonly List<Card> cards = new List<Card>();

        public List<Preset> Result { get; private set; }

        public PresetsForm(IMMDeviceEnumerator enumerator, List<Preset> presets)
        {
            using (var g = CreateGraphics()) k = g.DpiX / 96f;
            Text = "YealinkTray - presets";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Segoe UI", 10f);
            BackColor = PageColor;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            ClientSize = new Size(S(640), S(600));
            MinimumSize = new Size(S(520), S(400));

            renderChoices = Choices(enumerator, EDataFlow.Render, presets, true);
            captureChoices = Choices(enumerator, EDataFlow.Capture, presets, false);

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(S(20), S(16), S(20), S(16)) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var header = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, S(12)) };
            header.Controls.Add(new Label { Text = "Presets", AutoSize = true, Font = new Font("Segoe UI Semibold", 16f), Margin = new Padding(0) });
            header.Controls.Add(new Label
            {
                Text = "Output and microphone pairs. Double-clicking the tray icon cycles through the checked presets.",
                AutoSize = true,
                ForeColor = MutedColor,
                MaximumSize = new Size(S(600), 0),
                Margin = new Padding(0, S(4), 0, 0)
            });

            list = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Margin = new Padding(0) };
            list.Resize += delegate { FitCards(); };

            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, S(12), 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var add = FlatButton("+  Add preset", PageColor, AccentColor, 0);
            add.Click += delegate { var l = Read(); l.Add(new Preset { Name = "New preset" }); Fill(l); FocusLast(); };
            var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
            var cancel = FlatButton("Cancel", CardColor, Color.Black, 1);
            cancel.Click += delegate { DialogResult = DialogResult.Cancel; };
            var save = FlatButton("Save", AccentColor, Color.White, 0);
            save.Click += delegate { Result = Read(); DialogResult = DialogResult.OK; };
            actions.Controls.Add(cancel);
            actions.Controls.Add(save);
            footer.Controls.Add(add, 0, 0);
            footer.Controls.Add(actions, 2, 0);
            CancelButton = cancel;

            root.Controls.Add(header, 0, 0);
            root.Controls.Add(list, 0, 1);
            root.Controls.Add(footer, 0, 2);
            Controls.Add(root);

            Fill(presets);
        }

        int S(float px) { return (int)Math.Round(px * k); }

        Button FlatButton(string text, Color back, Color fore, int border)
        {
            var b = new Button
            {
                Text = text,
                AutoSize = true,
                BackColor = back,
                ForeColor = fore,
                FlatStyle = FlatStyle.Flat,
                Padding = new Padding(S(10), S(4), S(10), S(4)),
                Margin = new Padding(S(8), 0, 0, 0),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = border;
            b.FlatAppearance.BorderColor = BorderColor;
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(back, 0.1f);
            return b;
        }

        Button IconButton(string glyph, string tip, EventHandler click)
        {
            var b = new Button
            {
                Text = glyph,
                Font = new Font(IconFont, 9f),
                Size = new Size(S(32), S(30)),
                FlatStyle = FlatStyle.Flat,
                BackColor = CardColor,
                ForeColor = MutedColor,
                Margin = new Padding(S(2), 0, 0, 0),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(240, 240, 240);
            new ToolTip().SetToolTip(b, tip);
            // Cards are rebuilt after the click is handled: a button must not be disposed inside its own event.
            b.Click += delegate(object s, EventArgs e) { BeginInvoke(new Action(delegate { click(s, e); })); };
            return b;
        }

        // Devices to choose from; unplugged ones are marked, and a device a preset names that no longer exists is still listed.
        static List<DeviceChoice> Choices(IMMDeviceEnumerator en, EDataFlow flow, List<Preset> presets, bool render)
        {
            var list = new List<DeviceChoice> { new DeviceChoice { Id = "", Label = "- keep current -" } };
            var seen = new HashSet<string> { "" };
            foreach (var d in CoreAudio.KnownDevices(en, flow))
            {
                list.Add(new DeviceChoice { Id = d.Id, Name = d.Name, Label = d.Active ? d.Name : d.Name + " (not connected)" });
                seen.Add(d.Id);
            }
            foreach (var p in presets)
            {
                string id = render ? p.RenderId : p.CaptureId;
                if (seen.Add(id)) list.Add(new DeviceChoice { Id = id, Name = render ? p.RenderName : p.CaptureName, Label = "(device not found)" });
            }
            return list;
        }

        ComboBox DeviceCombo(List<DeviceChoice> choices, string selectedId)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, FlatStyle = FlatStyle.System, Margin = new Padding(0, S(4), 0, S(4)) };
            c.Items.AddRange(choices.ToArray());
            c.SelectedIndex = Math.Max(0, choices.FindIndex(x => x.Id == selectedId));
            c.DropDownWidth = S(460);
            return c;
        }

        // Owner-drawn picker: each item is drawn with a picture in front of its text.
        ComboBox PictureCombo(object[] items, object selected, int width, Action<Graphics, object, Rectangle> drawPicture)
        {
            var c = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = S(24),
                Width = S(width),
                Margin = new Padding(0, S(4), S(8), S(4))
            };
            c.Items.AddRange(items);
            c.SelectedItem = selected;
            c.DrawItem += delegate(object s, DrawItemEventArgs e)
            {
                e.DrawBackground();
                if (e.Index < 0) return;
                object item = c.Items[e.Index];
                int box = S(18);
                var pic = new Rectangle(e.Bounds.X + S(4), e.Bounds.Y + (e.Bounds.Height - box) / 2, box, box);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                drawPicture(e.Graphics, item, pic);
                var text = new Rectangle(pic.Right + S(8), e.Bounds.Y, e.Bounds.Right - pic.Right - S(8), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, item.ToString(), c.Font, text, e.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            return c;
        }

        sealed class GlyphItem
        {
            public Glyph Glyph;
            public override string ToString() { return Icons.GlyphLabel(Glyph); }
        }

        Panel IconRow(Card card, Preset p)
        {
            var glyphs = new List<object>();
            GlyphItem selectedGlyph = null;
            foreach (Glyph g in Enum.GetValues(typeof(Glyph)))
            {
                var item = new GlyphItem { Glyph = g };
                if (g == p.Icon) selectedGlyph = item;
                glyphs.Add(item);
            }
            card.Tint = PictureCombo(Icons.Palette, Icons.ColorByName(p.Color), 130, delegate(Graphics g, object item, Rectangle r)
            {
                using (var b = new SolidBrush(((PaletteColor)item).Color)) g.FillEllipse(b, r);
            });
            card.Glyph = PictureCombo(glyphs.ToArray(), selectedGlyph, 210, delegate(Graphics g, object item, Rectangle r)
            {
                // Drawn in the chosen color, on a tile that is light or dark like the taskbar.
                using (var tile = new SolidBrush(Icons.TaskbarColor())) g.FillRectangle(tile, r);
                var color = ((PaletteColor)card.Tint.SelectedItem).Color;
                using (var bmp = Icons.Draw(((GlyphItem)item).Glyph, color, r.Width - S(2)))
                    g.DrawImage(bmp, r.X + S(1), r.Y + S(1));
            });
            card.Tint.SelectedIndexChanged += delegate { card.Glyph.Invalidate(); };
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), BackColor = CardColor };
            row.Controls.Add(card.Glyph);
            row.Controls.Add(card.Tint);
            return row;
        }

        Card BuildCard(Preset p, int index, int count)
        {
            var card = new Card();
            var t = new TableLayoutPanel
            {
                ColumnCount = 3,
                RowCount = 5,
                BackColor = CardColor,
                Padding = new Padding(S(16), S(12), S(12), S(12)),
                Margin = new Padding(0, 0, 0, S(10))
            };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = RoundRect(new RectangleF(0.5f, 0.5f, t.Width - 1.5f, t.Height - 1.5f), S(8)))
                using (var pen = new Pen(BorderColor))
                    e.Graphics.DrawPath(pen, path);
            };
            t.Resize += delegate
            {
                using (var path = RoundRect(new RectangleF(0, 0, t.Width, t.Height), S(8))) t.Region = new Region(path);
                t.Invalidate();
            };

            card.Name = new TextBox
            {
                Text = p.Name,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI Semibold", 12f),
                BackColor = CardColor,
                Dock = DockStyle.Fill,
                Margin = new Padding(0, S(4), S(8), S(8))
            };
            var tools = new FlowLayoutPanel { AutoSize = true, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0), BackColor = CardColor };
            int i = index;
            if (index > 0) tools.Controls.Add(IconButton("", "Move up", delegate { MoveCard(i, -1); }));
            if (index < count - 1) tools.Controls.Add(IconButton("", "Move down", delegate { MoveCard(i, 1); }));
            tools.Controls.Add(IconButton("", "Delete", delegate { var l = Read(); l.RemoveAt(i); Fill(l); }));

            card.Render = DeviceCombo(renderChoices, p.RenderId);
            card.Capture = DeviceCombo(captureChoices, p.CaptureId);
            card.Cycle = new CheckBox { Text = "Double-click cycle", Checked = p.Cycle, AutoSize = true, Margin = new Padding(0, S(6), 0, 0) };

            t.Controls.Add(card.Name, 0, 0);
            t.SetColumnSpan(card.Name, 2);
            t.Controls.Add(tools, 2, 0);
            t.Controls.Add(FieldLabel("Output"), 0, 1);
            t.Controls.Add(card.Render, 1, 1);
            t.SetColumnSpan(card.Render, 2);
            t.Controls.Add(FieldLabel("Microphone"), 0, 2);
            t.Controls.Add(card.Capture, 1, 2);
            t.SetColumnSpan(card.Capture, 2);
            t.Controls.Add(FieldLabel("Icon"), 0, 3);
            var iconRow = IconRow(card, p);
            t.Controls.Add(iconRow, 1, 3);
            t.SetColumnSpan(iconRow, 2);
            t.Controls.Add(card.Cycle, 1, 4);
            t.SetColumnSpan(card.Cycle, 2);
            card.Panel = t;
            return card;
        }

        Label FieldLabel(string text)
        {
            return new Label { Text = text, AutoSize = true, ForeColor = MutedColor, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, S(16), 0) };
        }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void Fill(List<Preset> presets)
        {
            list.SuspendLayout();
            foreach (var c in cards) c.Panel.Dispose();
            list.Controls.Clear();
            cards.Clear();
            for (int i = 0; i < presets.Count; i++)
            {
                var c = BuildCard(presets[i], i, presets.Count);
                cards.Add(c);
                list.Controls.Add(c.Panel);
            }
            FitCards();
            list.ResumeLayout();
        }

        void FitCards()
        {
            int w = list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - S(4);
            foreach (var c in cards)
            {
                c.Panel.Size = new Size(w, c.Panel.GetPreferredSize(new Size(w, 0)).Height);
            }
        }

        void FocusLast()
        {
            if (cards.Count == 0) return;
            var last = cards[cards.Count - 1];
            list.ScrollControlIntoView(last.Panel);
            last.Name.Focus();
            last.Name.SelectAll();
        }

        List<Preset> Read()
        {
            var l = new List<Preset>();
            foreach (var c in cards)
            {
                var render = (DeviceChoice)c.Render.SelectedItem;
                var capture = (DeviceChoice)c.Capture.SelectedItem;
                var p = new Preset
                {
                    Name = c.Name.Text.Trim(),
                    RenderId = render.Id,
                    RenderName = render.Name,
                    CaptureId = capture.Id,
                    CaptureName = capture.Name,
                    Cycle = c.Cycle.Checked,
                    Icon = ((GlyphItem)c.Glyph.SelectedItem).Glyph,
                    Color = ((PaletteColor)c.Tint.SelectedItem).Name
                };
                if (p.Name == "") p.Name = "Preset " + (l.Count + 1);
                l.Add(p);
            }
            return l;
        }

        void MoveCard(int i, int delta)
        {
            var l = Read();
            int j = i + delta;
            if (j < 0 || j >= l.Count) return;
            var t = l[i];
            l[i] = l[j];
            l[j] = t;
            Fill(l);
        }
    }
}
