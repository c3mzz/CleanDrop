using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CleanDrop.UI
{
    public static class UiTheme
    {
        private static bool _isDarkMode = true;

        public static bool IsDarkMode
        {
            get { return _isDarkMode; }
        }

        public static Color Bg { get; private set; }
        public static Color Surface { get; private set; }
        public static Color SurfaceAlt { get; private set; }
        public static Color Border { get; private set; }
        public static Color Text { get; private set; }
        public static Color Muted { get; private set; }
        public static Color Accent { get; private set; }
        public static Color AccentFore { get; private set; }
        public static Color Success { get; private set; }
        public static Color Warning { get; private set; }
        public static Color Danger { get; private set; }
        public static Color ListSensitiveFore { get; private set; }

        static UiTheme()
        {
            SetDarkMode(true);
        }

        public static void SetDarkMode(bool dark)
        {
            _isDarkMode = dark;
            AccentFore = Color.White;

            if (dark)
            {
                Bg = Color.FromArgb(18, 21, 28);
                Surface = Color.FromArgb(27, 32, 43);
                SurfaceAlt = Color.FromArgb(36, 43, 58);
                Border = Color.FromArgb(56, 67, 88);
                Text = Color.FromArgb(230, 237, 243);
                Muted = Color.FromArgb(148, 160, 174);
                Accent = Color.FromArgb(59, 130, 246);
                Success = Color.FromArgb(34, 197, 94);
                Warning = Color.FromArgb(245, 158, 11);
                Danger = Color.FromArgb(239, 68, 68);
                ListSensitiveFore = Color.FromArgb(252, 165, 165);
            }
            else
            {
                Bg = Color.FromArgb(244, 246, 250);
                Surface = Color.FromArgb(255, 255, 255);
                SurfaceAlt = Color.FromArgb(232, 237, 245);
                Border = Color.FromArgb(203, 213, 225);
                Text = Color.FromArgb(15, 23, 42);
                Muted = Color.FromArgb(71, 85, 105);
                Accent = Color.FromArgb(37, 99, 235);
                Success = Color.FromArgb(21, 128, 61);
                Warning = Color.FromArgb(180, 83, 9);
                Danger = Color.FromArgb(220, 38, 38);
                ListSensitiveFore = Color.FromArgb(185, 28, 28);
            }
        }

        public static float DpiScale(Control c)
        {
            try
            {
                if (c != null && !c.IsDisposed)
                {
                    using (Graphics g = c.CreateGraphics())
                    {
                        if (g.DpiX > 0f)
                        {
                            return Math.Max(1.0f, g.DpiX / 96f);
                        }
                    }
                }
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    if (g.DpiX > 0f)
                    {
                        return Math.Max(1.0f, g.DpiX / 96f);
                    }
                }
            }
            catch
            {
            }
            return 1.0f;
        }

        public static int S(Control c, int px)
        {
            return (int)Math.Round(px * DpiScale(c));
        }

        public static ToolStripRenderer CreateMenuRenderer()
        {
            return new CleanDropMenuRenderer();
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static void ApplyFormTheme(Form form)
        {
            if (form == null) return;
            form.BackColor = Bg;
            form.ForeColor = Text;
            if (form.Font == null || form.Font.Name != "Segoe UI" || Math.Abs(form.Font.Size - 9.5f) > 0.05f)
            {
                form.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            }
        }

        public static Button CreateButton(string text, Color backColor, int width, int height)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.Width = width;
            btn.Height = height;
            btn.FlatStyle = FlatStyle.Flat;
            btn.FlatAppearance.BorderSize = 1;
            btn.AutoEllipsis = true;
            btn.Cursor = Cursors.Hand;
            btn.UseVisualStyleBackColor = false;
            ApplyButtonStyle(btn, backColor);
            return btn;
        }

        public static void ApplyButtonStyle(Button btn, Color backColor)
        {
            if (btn == null) return;
            bool isAccent = backColor.ToArgb() == Accent.ToArgb();
            btn.BackColor = backColor;
            btn.ForeColor = isAccent ? AccentFore : Text;
            btn.FlatAppearance.BorderColor = isAccent ? Accent : Border;
            btn.FlatAppearance.MouseOverBackColor = isAccent
                ? BlendColor(Accent, Color.White, 0.12f)
                : BlendColor(backColor, Accent, _isDarkMode ? 0.16f : 0.10f);
            btn.FlatAppearance.MouseDownBackColor = isAccent
                ? BlendColor(Accent, Color.Black, 0.15f)
                : BlendColor(backColor, Accent, _isDarkMode ? 0.28f : 0.18f);
        }

        public static Label CreateLabel(string text, Color color, float size, FontStyle style)
        {
            Label lbl = new Label();
            lbl.Text = text;
            lbl.ForeColor = color;
            lbl.AutoSize = true;
            lbl.Font = new Font("Segoe UI", size, style);
            return lbl;
        }

        public static Icon CreateStatusIcon(Color badgeColor, string overlayText)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);

                    // Shield outline
                    PointF[] shield = new PointF[]
                    {
                        new PointF(16, 2),
                        new PointF(28, 6),
                        new PointF(27, 17),
                        new PointF(16, 30),
                        new PointF(5, 17),
                        new PointF(4, 6)
                    };
                    using (SolidBrush bgBrush = new SolidBrush(Color.FromArgb(24, 30, 42)))
                    using (Pen borderPen = new Pen(badgeColor, 2.2f))
                    {
                        g.FillPolygon(bgBrush, shield);
                        g.DrawPolygon(borderPen, shield);
                    }

                    // Droplet center
                    using (GraphicsPath drop = new GraphicsPath())
                    {
                        drop.AddBezier(new PointF(16, 7), new PointF(22, 14), new PointF(21, 22), new PointF(16, 22));
                        drop.AddBezier(new PointF(16, 22), new PointF(11, 22), new PointF(10, 14), new PointF(16, 7));
                        using (SolidBrush dropBrush = new SolidBrush(badgeColor))
                        {
                            g.FillPath(dropBrush, drop);
                        }
                    }

                    if (!string.IsNullOrEmpty(overlayText))
                    {
                        Rectangle badgeRect = new Rectangle(13, 16, 19, 15);
                        using (SolidBrush pill = new SolidBrush(Color.FromArgb(235, 18, 21, 28)))
                        using (Pen pillPen = new Pen(badgeColor, 1.2f))
                        using (Font f = new Font("Segoe UI", 7.5f, FontStyle.Bold))
                        using (StringFormat sf = new StringFormat())
                        {
                            sf.Alignment = StringAlignment.Center;
                            sf.LineAlignment = StringAlignment.Center;
                            g.FillRectangle(pill, badgeRect);
                            g.DrawRectangle(pillPen, badgeRect);
                            g.DrawString(overlayText, f, Brushes.White, badgeRect, sf);
                        }
                    }
                }

                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(hIcon))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return string.Format("{0:F1} KB", bytes / 1024.0);
            return string.Format("{0:F2} MB", bytes / (1024.0 * 1024.0));
        }

        private static Color BlendColor(Color a, Color b, float t)
        {
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            int r = (int)Math.Round(a.R + (b.R - a.R) * t);
            int g = (int)Math.Round(a.G + (b.G - a.G) * t);
            int bl = (int)Math.Round(a.B + (b.B - a.B) * t);
            return Color.FromArgb(r, g, bl);
        }

        private class CleanDropColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground
            {
                get { return UiTheme.Surface; }
            }

            public override Color ImageMarginGradientBegin
            {
                get { return UiTheme.Surface; }
            }

            public override Color ImageMarginGradientMiddle
            {
                get { return UiTheme.Surface; }
            }

            public override Color ImageMarginGradientEnd
            {
                get { return UiTheme.Surface; }
            }

            public override Color MenuBorder
            {
                get { return UiTheme.Border; }
            }

            public override Color MenuItemBorder
            {
                get { return UiTheme.Accent; }
            }

            public override Color MenuItemSelected
            {
                get { return UiTheme.SurfaceAlt; }
            }

            public override Color MenuItemSelectedGradientBegin
            {
                get { return UiTheme.SurfaceAlt; }
            }

            public override Color MenuItemSelectedGradientEnd
            {
                get { return UiTheme.SurfaceAlt; }
            }

            public override Color MenuItemPressedGradientBegin
            {
                get { return UiTheme.SurfaceAlt; }
            }

            public override Color MenuItemPressedGradientEnd
            {
                get { return UiTheme.SurfaceAlt; }
            }

            public override Color SeparatorDark
            {
                get { return UiTheme.Border; }
            }

            public override Color SeparatorLight
            {
                get { return UiTheme.Border; }
            }

            public override Color CheckBackground
            {
                get { return UiTheme.Accent; }
            }

            public override Color CheckSelectedBackground
            {
                get { return UiTheme.Accent; }
            }

            public override Color CheckPressedBackground
            {
                get { return UiTheme.Accent; }
            }
        }

        private class CleanDropMenuRenderer : ToolStripProfessionalRenderer
        {
            public CleanDropMenuRenderer()
                : base(new CleanDropColorTable())
            {
                RoundedEdges = false;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                using (SolidBrush b = new SolidBrush(UiTheme.Surface))
                {
                    e.Graphics.FillRectangle(b, e.AffectedBounds);
                }
            }

            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
            {
                using (SolidBrush b = new SolidBrush(UiTheme.Surface))
                {
                    e.Graphics.FillRectangle(b, e.AffectedBounds);
                }
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                Rectangle r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
                using (Pen p = new Pen(UiTheme.Border))
                {
                    e.Graphics.DrawRectangle(p, r);
                }
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                Rectangle r = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
                if (e.Item.Selected && e.Item.Enabled)
                {
                    using (SolidBrush b = new SolidBrush(UiTheme.SurfaceAlt))
                    using (Pen p = new Pen(UiTheme.Border))
                    {
                        e.Graphics.FillRectangle(b, r);
                        e.Graphics.DrawRectangle(p, r);
                    }
                }
                else
                {
                    using (SolidBrush b = new SolidBrush(UiTheme.Surface))
                    {
                        e.Graphics.FillRectangle(b, new Rectangle(0, 0, e.Item.Width, e.Item.Height));
                    }
                }
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? UiTheme.Text : UiTheme.Muted;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using (Pen p = new Pen(UiTheme.Border))
                {
                    e.Graphics.DrawLine(p, 6, y, e.Item.Width - 6, y);
                }
            }

            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = e.Item != null && e.Item.Enabled ? UiTheme.Text : UiTheme.Muted;
                base.OnRenderArrow(e);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                Rectangle box = new Rectangle(e.ImageRectangle.Left + 1, e.ImageRectangle.Top + 1,
                    e.ImageRectangle.Width - 2, e.ImageRectangle.Height - 2);
                using (SolidBrush bg = new SolidBrush(UiTheme.Accent))
                {
                    e.Graphics.FillRectangle(bg, box);
                }
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (Pen checkPen = new Pen(Color.White, 2f))
                {
                    Point p1 = new Point(box.Left + 3, box.Top + box.Height / 2);
                    Point p2 = new Point(box.Left + box.Width / 2 - 1, box.Bottom - 4);
                    Point p3 = new Point(box.Right - 3, box.Top + 4);
                    e.Graphics.DrawLines(checkPen, new Point[] { p1, p2, p3 });
                }
            }
        }
    }
}
