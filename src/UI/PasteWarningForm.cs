using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Windows.Forms;
using CleanDrop.Config;
using CleanDrop.Sanitizer;

namespace CleanDrop.UI
{
    public class PasteWarningForm : Form
    {
        private readonly string _titleLine;
        private readonly MetadataReport _meta;
        private readonly WatermarkReport _watermark;
        private readonly Action<SanitizePreset> _onSanitize;
        private readonly Action<SanitizePreset> _onInspect;
        private readonly Action _onKeepOriginal;
        private readonly int _sourceWidth;
        private readonly int _sourceHeight;
        private readonly bool _hasSourceThumbnail;

        private ToolTip _toolTip;
        private TableLayoutPanel _root;
        private TableLayoutPanel _headerGrid;
        private PictureBox _thumbBox;
        private Bitmap _thumbImage;
        private Label _lblHeader;
        private Label _lblInfo;
        private TextBox _detailsBox;
        private TableLayoutPanel _actionRow;
        private ComboBox _presetCombo;
        private Button _btnSanitize;
        private Button _btnInspect;
        private Button _btnKeep;

        private bool _actionHandled;

        public PasteWarningForm(
            Bitmap previewBitmap,
            MetadataReport meta,
            WatermarkReport watermark,
            SanitizePreset defaultPreset,
            Action<SanitizePreset> onSanitize,
            Action<SanitizePreset> onInspect,
            Action onKeepOriginal)
            : this(null, previewBitmap, meta, watermark, defaultPreset, onSanitize, onInspect, onKeepOriginal)
        {
        }

        public PasteWarningForm(
            string titleLine,
            Bitmap previewThumbnail,
            MetadataReport meta,
            WatermarkReport watermark,
            SanitizePreset defaultPreset,
            Action<SanitizePreset> onSanitize,
            Action<SanitizePreset> onInspect,
            Action onKeepOriginal)
        {
            _titleLine = titleLine;
            _meta = meta;
            _watermark = watermark;
            _onSanitize = onSanitize;
            _onInspect = onInspect;
            _onKeepOriginal = onKeepOriginal;

            if (previewThumbnail != null)
            {
                try
                {
                    _sourceWidth = previewThumbnail.Width;
                    _sourceHeight = previewThumbnail.Height;
                }
                catch
                {
                }
                _thumbImage = CreateSafeThumbnail(previewThumbnail, 180);
                _hasSourceThumbnail = _thumbImage != null;
            }

            InitializeLayout(defaultPreset);
            ApplyTheme();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        public void ApplyTheme()
        {
            if (IsDisposed) return;

            UiTheme.ApplyFormTheme(this);

            _root.BackColor = UiTheme.Bg;
            _headerGrid.BackColor = UiTheme.Bg;
            _actionRow.BackColor = UiTheme.Bg;

            _thumbBox.BackColor = UiTheme.SurfaceAlt;
            if (!_hasSourceThumbnail)
            {
                RebuildFileBadgeImage();
            }

            bool hasAlert = (_watermark != null && _watermark.RiskLevel >= WatermarkRiskLevel.Low) ||
                            (_meta != null && _meta.Entries.Count > 0);
            Color hdrColor = UiTheme.Accent;
            if (_watermark != null && _watermark.RiskLevel == WatermarkRiskLevel.High) hdrColor = UiTheme.Danger;
            else if (_watermark != null && _watermark.RiskLevel == WatermarkRiskLevel.Medium) hdrColor = UiTheme.Warning;
            else if (hasAlert) hdrColor = UiTheme.Warning;

            _lblHeader.ForeColor = hdrColor;
            _lblInfo.ForeColor = UiTheme.Text;

            _detailsBox.BackColor = UiTheme.Surface;
            _detailsBox.ForeColor = UiTheme.Muted;

            _presetCombo.BackColor = UiTheme.Surface;
            _presetCombo.ForeColor = UiTheme.Text;

            UiTheme.ApplyButtonStyle(_btnSanitize, UiTheme.Accent);
            UiTheme.ApplyButtonStyle(_btnInspect, UiTheme.SurfaceAlt);
            UiTheme.ApplyButtonStyle(_btnKeep, UiTheme.SurfaceAlt);

            Invalidate(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_detailsBox != null && !_detailsBox.IsDisposed)
            {
                _detailsBox.SelectionStart = 0;
                _detailsBox.SelectionLength = 0;
            }
            if (_btnSanitize != null && !_btnSanitize.IsDisposed)
            {
                ActiveControl = _btnSanitize;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            DisposeThumbImage();
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DisposeThumbImage();
                if (_toolTip != null)
                {
                    _toolTip.Dispose();
                    _toolTip = null;
                }
            }
            base.Dispose(disposing);
        }

        private void DisposeThumbImage()
        {
            if (_thumbBox != null && !_thumbBox.IsDisposed)
            {
                _thumbBox.Image = null;
            }
            if (_thumbImage != null)
            {
                _thumbImage.Dispose();
                _thumbImage = null;
            }
        }

        private int S(int px)
        {
            return UiTheme.S(this, px);
        }

        private void InitializeLayout(SanitizePreset defaultPreset)
        {
            AutoScaleMode = AutoScaleMode.None;
            UiTheme.ApplyFormTheme(this);
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            TopMost = true;
            ShowInTaskbar = false;
            Text = "CleanDrop — Pre-Paste Guard";

            _toolTip = new ToolTip();

            _root = new TableLayoutPanel();
            _root.Dock = DockStyle.Fill;
            _root.ColumnCount = 1;
            _root.RowCount = 3;
            _root.Padding = new Padding(S(14), S(12), S(14), S(12));
            _root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Header row: Thumbnail + Title/Summary
            _headerGrid = new TableLayoutPanel();
            _headerGrid.Dock = DockStyle.Fill;
            _headerGrid.AutoSize = true;
            _headerGrid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _headerGrid.ColumnCount = 2;
            _headerGrid.RowCount = 1;
            _headerGrid.Margin = Padding.Empty;
            _headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(86)));
            _headerGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _headerGrid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _thumbBox = new PictureBox();
            _thumbBox.Size = new Size(S(78), S(78));
            _thumbBox.SizeMode = PictureBoxSizeMode.Zoom;
            _thumbBox.BorderStyle = BorderStyle.FixedSingle;
            _thumbBox.Margin = new Padding(0, 0, S(8), 0);
            if (_thumbImage != null)
            {
                _thumbBox.Image = _thumbImage;
            }

            TableLayoutPanel textStack = new TableLayoutPanel();
            textStack.Dock = DockStyle.Fill;
            textStack.AutoSize = true;
            textStack.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            textStack.ColumnCount = 1;
            textStack.RowCount = 2;
            textStack.Margin = Padding.Empty;
            textStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            textStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            textStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            bool hasAlert = (_watermark != null && _watermark.RiskLevel >= WatermarkRiskLevel.Low) ||
                            (_meta != null && _meta.Entries.Count > 0);
            string hdrText = !string.IsNullOrEmpty(_titleLine)
                ? _titleLine
                : (hasAlert
                    ? "Image Metadata / Watermark Warning"
                    : "Clipboard Image Ready (Strip & Re-Encode?)");

            _lblHeader = new Label();
            _lblHeader.Text = hdrText;
            _lblHeader.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
            _lblHeader.AutoSize = false;
            _lblHeader.AutoEllipsis = true;
            _lblHeader.Dock = DockStyle.Fill;
            _lblHeader.Height = S(24);
            _lblHeader.Margin = new Padding(0, 0, 0, S(4));
            _toolTip.SetToolTip(_lblHeader, hdrText);

            int metaCount = _meta != null ? _meta.Entries.Count : 0;
            string dimsOrType = BuildSummaryPrefix();
            string wmSummary = _watermark != null ? _watermark.Summary : "Clean";

            _lblInfo = new Label();
            _lblInfo.Text = string.Format("{0}  |  {1} metadata tag(s)  |  {2}", dimsOrType, metaCount, wmSummary);
            _lblInfo.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            _lblInfo.AutoSize = true;
            _lblInfo.Dock = DockStyle.Fill;
            _lblInfo.Margin = Padding.Empty;

            textStack.Controls.Add(_lblHeader, 0, 0);
            textStack.Controls.Add(_lblInfo, 0, 1);

            _headerGrid.Controls.Add(_thumbBox, 0, 0);
            _headerGrid.Controls.Add(textStack, 1, 0);

            // Details box
            _detailsBox = new TextBox();
            _detailsBox.Dock = DockStyle.Fill;
            _detailsBox.Multiline = true;
            _detailsBox.ReadOnly = true;
            _detailsBox.TabStop = false;
            _detailsBox.WordWrap = true;
            _detailsBox.ScrollBars = ScrollBars.Vertical;
            _detailsBox.BorderStyle = BorderStyle.FixedSingle;
            _detailsBox.Font = new Font("Consolas", 8.4f);
            _detailsBox.Margin = new Padding(0, S(10), 0, S(10));
            _detailsBox.MinimumSize = new Size(0, S(76));
            _detailsBox.Text = BuildSignalDetails();
            _detailsBox.SelectionStart = 0;
            _detailsBox.SelectionLength = 0;

            // Action row
            _actionRow = new TableLayoutPanel();
            _actionRow.Dock = DockStyle.Fill;
            _actionRow.AutoSize = true;
            _actionRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _actionRow.ColumnCount = 4;
            _actionRow.RowCount = 1;
            _actionRow.Margin = Padding.Empty;
            _actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _actionRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _actionRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _presetCombo = new ComboBox();
            _presetCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _presetCombo.Dock = DockStyle.Fill;
            _presetCombo.Margin = new Padding(0, S(3), S(8), 0);
            _presetCombo.Items.Add("Stealth Clean");
            _presetCombo.Items.Add("Metadata Only");
            _presetCombo.SelectedIndex = defaultPreset == SanitizePreset.Stealth ? 0 : 1;

            _btnSanitize = UiTheme.CreateButton("Sanitize Now", UiTheme.Accent, S(116), S(30));
            _btnSanitize.Margin = new Padding(0, 0, S(6), 0);
            _btnSanitize.Click += delegate
            {
                SanitizePreset p = SelectedPreset();
                ExecuteActionAndClose(delegate
                {
                    if (_onSanitize != null) _onSanitize(p);
                });
            };

            _btnInspect = UiTheme.CreateButton("Inspect", UiTheme.SurfaceAlt, S(74), S(30));
            _btnInspect.Margin = new Padding(0, 0, S(6), 0);
            _btnInspect.Click += delegate
            {
                SanitizePreset p = SelectedPreset();
                ExecuteActionAndClose(delegate
                {
                    if (_onInspect != null) _onInspect(p);
                });
            };

            _btnKeep = UiTheme.CreateButton("Keep", UiTheme.SurfaceAlt, S(66), S(30));
            _btnKeep.Margin = Padding.Empty;
            _btnKeep.Click += delegate
            {
                ExecuteActionAndClose(delegate
                {
                    if (_onKeepOriginal != null) _onKeepOriginal();
                });
            };

            _actionRow.Controls.Add(_presetCombo, 0, 0);
            _actionRow.Controls.Add(_btnSanitize, 1, 0);
            _actionRow.Controls.Add(_btnInspect, 2, 0);
            _actionRow.Controls.Add(_btnKeep, 3, 0);

            _root.Controls.Add(_headerGrid, 0, 0);
            _root.Controls.Add(_detailsBox, 0, 1);
            _root.Controls.Add(_actionRow, 0, 2);

            Controls.Add(_root);

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int targetW = Math.Min(S(490), wa.Width - S(32));
            int targetH = Math.Min(S(284), wa.Height - S(32));
            ClientSize = new Size(Math.Max(S(420), targetW), Math.Max(S(240), targetH));

            StartPosition = FormStartPosition.Manual;
            int x = Math.Max(wa.Left + S(8), wa.Right - Width - S(16));
            int y = Math.Max(wa.Top + S(8), wa.Bottom - Height - S(16));
            Location = new Point(x, y);
        }

        private void ExecuteActionAndClose(Action action)
        {
            if (_actionHandled)
            {
                return;
            }
            _actionHandled = true;
            Hide();
            try
            {
                if (action != null)
                {
                    action();
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    Close();
                }
            }
        }

        private SanitizePreset SelectedPreset()
        {
            return _presetCombo.SelectedIndex == 0 ? SanitizePreset.Stealth : SanitizePreset.MetadataOnly;
        }

        private string BuildSummaryPrefix()
        {
            int w = _meta != null && _meta.Width > 0 ? _meta.Width : _sourceWidth;
            int h = _meta != null && _meta.Height > 0 ? _meta.Height : _sourceHeight;
            if (w > 0 && h > 0)
            {
                string typePrefix = (_meta != null && !string.IsNullOrEmpty(_meta.FileType) && _meta.FileType != "Clipboard Bitmap")
                    ? _meta.FileType + " "
                    : string.Empty;
                return string.Format("{0}{1}x{2} px", typePrefix, w, h);
            }
            if (_meta != null && !string.IsNullOrEmpty(_meta.FileType))
            {
                if (_meta.FileSizeBytes > 0)
                {
                    return string.Format("{0} ({1})", _meta.FileType, UiTheme.FormatBytes(_meta.FileSizeBytes));
                }
                return _meta.FileType;
            }
            return "Clipboard File";
        }

        private string BuildSignalDetails()
        {
            StringBuilder sb = new StringBuilder();
            if (_watermark != null && _watermark.Signals.Count > 0)
            {
                for (int i = 0; i < _watermark.Signals.Count; i++)
                {
                    WatermarkSignal s = _watermark.Signals[i];
                    sb.AppendLine(string.Format("[{0}] {1}: {2}", s.Confidence, s.Source, s.Detail));
                }
            }
            if (_meta != null && _meta.Entries.Count > 0)
            {
                int limit = Math.Min(_meta.Entries.Count, 8);
                for (int i = 0; i < limit; i++)
                {
                    MetadataEntry e = _meta.Entries[i];
                    sb.AppendLine(string.Format("[{0}] {1}: {2}", e.Category, e.Key, e.Value));
                }
                if (_meta.Entries.Count > limit)
                {
                    sb.AppendLine(string.Format("... and {0} more metadata tag(s)", _meta.Entries.Count - limit));
                }
            }
            if (sb.Length == 0)
            {
                sb.AppendLine("No watermark/provenance signatures triggered.");
                sb.AppendLine("Tip: Stealth Clean still breaks pixel hashes before pasting.");
            }
            return sb.ToString();
        }

        private void RebuildFileBadgeImage()
        {
            DisposeThumbImage();
            string label = (_meta != null && !string.IsNullOrEmpty(_meta.FileType))
                ? _meta.FileType.ToUpperInvariant()
                : "FILE";
            if (label.Length > 6) label = label.Substring(0, 6);

            Bitmap bmp = new Bitmap(96, 96);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(UiTheme.SurfaceAlt);

                Rectangle docRect = new Rectangle(20, 12, 56, 72);
                using (SolidBrush docBrush = new SolidBrush(UiTheme.Surface))
                using (Pen borderPen = new Pen(UiTheme.Border, 2f))
                {
                    g.FillRectangle(docBrush, docRect);
                    g.DrawRectangle(borderPen, docRect);
                }

                Rectangle pill = new Rectangle(12, 46, 72, 24);
                using (SolidBrush pillBrush = new SolidBrush(UiTheme.Accent))
                using (Font f = new Font("Segoe UI", 11f, FontStyle.Bold))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.FillRectangle(pillBrush, pill);
                    g.DrawString(label, f, Brushes.White, pill, sf);
                }
            }

            _thumbImage = bmp;
            _thumbBox.Image = _thumbImage;
        }

        private static Bitmap CreateSafeThumbnail(Bitmap src, int maxDim)
        {
            if (src == null) return null;
            try
            {
                int w = src.Width;
                int h = src.Height;
                if (w <= 0 || h <= 0) return null;
                double scale = Math.Min(1.0, (double)maxDim / Math.Max(w, h));
                int tw = Math.Max(1, (int)Math.Round(w * scale));
                int th = Math.Max(1, (int)Math.Round(h * scale));
                Bitmap dst = new Bitmap(tw, th);
                using (Graphics g = Graphics.FromImage(dst))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, tw, th);
                }
                return dst;
            }
            catch
            {
                return null;
            }
        }
    }
}
