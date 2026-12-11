using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using CleanDrop.Config;
using CleanDrop.Sanitizer;

namespace CleanDrop.UI
{
    public class DiffForm : Form
    {
        private readonly SanitizeResult _result;
        private readonly AppConfig _config;
        private readonly Action<bool> _onToggleAlwaysShow;
        private readonly Action<string> _onCopyFile;
        private readonly bool _isFileResult;

        private ToolTip _toolTip;
        private TableLayoutPanel _header;
        private Label _lblTitle;
        private Label _lblSub;
        private Label _lblWm;

        private TableLayoutPanel _middle;
        private ListView _listView;
        private TextBox _summaryBox;

        private TableLayoutPanel _bottom;
        private CheckBox _chkAlwaysDiff;
        private FlowLayoutPanel _btnFlow;
        private Panel _dragChip;
        private Label _dragLbl;
        private Button _btnCopy;
        private Button _btnFolder;
        private Button _btnClose;

        private Point _dragStartPoint;
        private bool _dragPending;
        private bool _resizingColumns;

        public DiffForm(SanitizeResult result, AppConfig config, Action<bool> onToggleAlwaysShow, Action<string> onCopyFile)
        {
            _result = result;
            _config = config;
            _onToggleAlwaysShow = onToggleAlwaysShow;
            _onCopyFile = onCopyFile;
            _isFileResult = result != null && !string.IsNullOrEmpty(result.OutputPath) && File.Exists(result.OutputPath);

            InitializeLayout();
            ApplyTheme();
        }

        public void ApplyTheme()
        {
            if (IsDisposed) return;

            UiTheme.ApplyFormTheme(this);

            _header.BackColor = UiTheme.Surface;
            _lblTitle.ForeColor = UiTheme.Text;

            int afterCount = (_result != null && _result.AfterReport != null) ? _result.AfterReport.Entries.Count : 0;
            _lblSub.ForeColor = afterCount == 0 ? UiTheme.Success : UiTheme.Warning;

            Color wmColor = UiTheme.Muted;
            if (_result != null && _result.WatermarkBefore != null)
            {
                if (_result.WatermarkBefore.RiskLevel == WatermarkRiskLevel.High) wmColor = UiTheme.Danger;
                else if (_result.WatermarkBefore.RiskLevel == WatermarkRiskLevel.Medium) wmColor = UiTheme.Warning;
                else if (_result.WatermarkBefore.RiskLevel == WatermarkRiskLevel.None) wmColor = UiTheme.Success;
            }
            _lblWm.ForeColor = wmColor;

            _middle.BackColor = UiTheme.Bg;
            _listView.BackColor = UiTheme.SurfaceAlt;
            _listView.ForeColor = UiTheme.Text;
            for (int i = 0; i < _listView.Items.Count; i++)
            {
                ListViewItem item = _listView.Items[i];
                string kind = item.Tag as string;
                if (kind == "sensitive")
                {
                    item.ForeColor = UiTheme.ListSensitiveFore;
                }
                else if (kind == "clean")
                {
                    item.ForeColor = UiTheme.Success;
                }
                else
                {
                    item.ForeColor = UiTheme.Text;
                }
            }

            _summaryBox.BackColor = UiTheme.Surface;
            _summaryBox.ForeColor = UiTheme.Text;

            _bottom.BackColor = UiTheme.Surface;
            _btnFlow.BackColor = UiTheme.Surface;
            _chkAlwaysDiff.ForeColor = UiTheme.Text;
            _chkAlwaysDiff.BackColor = UiTheme.Surface;

            if (_dragChip != null)
            {
                _dragChip.BackColor = UiTheme.Accent;
            }
            if (_dragLbl != null)
            {
                _dragLbl.ForeColor = UiTheme.AccentFore;
            }
            if (_btnCopy != null)
            {
                UiTheme.ApplyButtonStyle(_btnCopy, UiTheme.SurfaceAlt);
            }
            if (_btnFolder != null)
            {
                UiTheme.ApplyButtonStyle(_btnFolder, UiTheme.SurfaceAlt);
            }
            UiTheme.ApplyButtonStyle(_btnClose, UiTheme.SurfaceAlt);

            Invalidate(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ResizeListViewColumns();
            if (_summaryBox != null && !_summaryBox.IsDisposed)
            {
                _summaryBox.SelectionStart = 0;
                _summaryBox.SelectionLength = 0;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _toolTip != null)
            {
                _toolTip.Dispose();
                _toolTip = null;
            }
            base.Dispose(disposing);
        }

        private int S(int px)
        {
            return UiTheme.S(this, px);
        }

        private void InitializeLayout()
        {
            AutoScaleMode = AutoScaleMode.None;
            UiTheme.ApplyFormTheme(this);
            Text = "CleanDrop — Before / After Diff";
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = true;

            _toolTip = new ToolTip();

            // Header panel (responsive AutoSize TableLayoutPanel)
            _header = new TableLayoutPanel();
            _header.Dock = DockStyle.Top;
            _header.AutoSize = true;
            _header.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _header.ColumnCount = 1;
            _header.RowCount = 3;
            _header.Padding = new Padding(S(14), S(10), S(14), S(10));
            _header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            bool isEphemeral = _result != null && _result.IsEphemeralClipboardCopy;
            bool isClipUpdated = _result != null && _result.IsClipboardUpdated;
            string fileName = _isFileResult ? Path.GetFileName(_result.OutputPath) : "Clipboard Image";
            string titleText;
            string titleTip;
            if (isEphemeral && isClipUpdated)
            {
                titleText = string.Format("Sanitized (Clipboard Only): {0}  [{1}]", fileName, _result.PresetUsed);
                titleTip = "Clipboard only (original file untouched)";
            }
            else if (isEphemeral && !isClipUpdated)
            {
                titleText = string.Format("Inspect Preview (Clipboard Unchanged): {0}  [{1}]", fileName, _result.PresetUsed);
                titleTip = "Preview only (clipboard still holds original file)";
            }
            else
            {
                titleText = string.Format("Sanitized: {0}  [{1}]", fileName, _result.PresetUsed);
                titleTip = _isFileResult ? _result.OutputPath : titleText;
            }

            _lblTitle = new Label();
            _lblTitle.Text = titleText;
            _lblTitle.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            _lblTitle.AutoSize = false;
            _lblTitle.AutoEllipsis = true;
            _lblTitle.Dock = DockStyle.Fill;
            _lblTitle.Height = S(24);
            _lblTitle.Margin = new Padding(0, 0, 0, S(4));
            _toolTip.SetToolTip(_lblTitle, titleTip);

            int beforeCount = _result.BeforeReport != null ? _result.BeforeReport.Entries.Count : 0;
            int afterCount = _result.AfterReport != null ? _result.AfterReport.Entries.Count : 0;
            string sizeInfo = string.Empty;
            if (_result.BeforeReport != null && _result.AfterReport != null && _isFileResult)
            {
                sizeInfo = string.Format("Size: {0} -> {1}",
                    UiTheme.FormatBytes(_result.BeforeReport.FileSizeBytes),
                    UiTheme.FormatBytes(_result.AfterReport.FileSizeBytes));
                if (_result.BeforeReport.Width > 0 && _result.AfterReport.Width > 0)
                {
                    sizeInfo += string.Format("   |   Dimensions: {0}x{1} -> {2}x{3}",
                        _result.BeforeReport.Width, _result.BeforeReport.Height,
                        _result.AfterReport.Width, _result.AfterReport.Height);
                }
            }
            else if (_result.BeforeReport != null && _result.AfterReport != null)
            {
                sizeInfo = string.Format("Dimensions: {0}x{1} -> {2}x{3}",
                    _result.BeforeReport.Width, _result.BeforeReport.Height,
                    _result.AfterReport.Width, _result.AfterReport.Height);
            }

            _lblSub = new Label();
            _lblSub.Text = string.Format("Metadata: {0} tag(s) removed -> {1} remaining   |   {2}",
                beforeCount, afterCount, sizeInfo);
            _lblSub.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            _lblSub.AutoSize = true;
            _lblSub.Dock = DockStyle.Fill;
            _lblSub.Margin = new Padding(0, 0, 0, S(4));

            string wmText = _result.WatermarkBefore != null
                ? "Watermark/Provenance Check: " + _result.WatermarkBefore.Summary
                : "Watermark/Provenance Check: Not run";
            _lblWm = new Label();
            _lblWm.Text = wmText;
            _lblWm.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _lblWm.AutoSize = true;
            _lblWm.Dock = DockStyle.Fill;
            _lblWm.Margin = Padding.Empty;

            _header.Controls.Add(_lblTitle, 0, 0);
            _header.Controls.Add(_lblSub, 0, 1);
            _header.Controls.Add(_lblWm, 0, 2);

            // Bottom action bar (responsive TableLayoutPanel + FlowLayoutPanel)
            _bottom = new TableLayoutPanel();
            _bottom.Dock = DockStyle.Bottom;
            _bottom.AutoSize = true;
            _bottom.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _bottom.ColumnCount = 2;
            _bottom.RowCount = 1;
            _bottom.Padding = new Padding(S(12), S(10), S(12), S(10));
            _bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _bottom.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _chkAlwaysDiff = new CheckBox();
            _chkAlwaysDiff.Text = "Always show diff";
            _chkAlwaysDiff.Checked = _config != null && _config.ShowDiffAfterClean;
            _chkAlwaysDiff.AutoSize = true;
            _chkAlwaysDiff.Anchor = AnchorStyles.Left;
            _chkAlwaysDiff.Margin = new Padding(S(2), S(4), S(10), S(4));
            _chkAlwaysDiff.CheckedChanged += delegate
            {
                if (_onToggleAlwaysShow != null)
                {
                    _onToggleAlwaysShow(_chkAlwaysDiff.Checked);
                }
            };

            _btnFlow = new FlowLayoutPanel();
            _btnFlow.AutoSize = true;
            _btnFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _btnFlow.WrapContents = false;
            _btnFlow.FlowDirection = FlowDirection.LeftToRight;
            _btnFlow.Anchor = AnchorStyles.Right;
            _btnFlow.Margin = Padding.Empty;

            if (_isFileResult)
            {
                _dragChip = new Panel();
                _dragChip.Width = S(138);
                _dragChip.Height = S(32);
                _dragChip.Margin = new Padding(0, 0, S(6), 0);
                _dragChip.Cursor = Cursors.Hand;

                _dragLbl = new Label();
                _dragLbl.Text = "Drag to Website";
                _dragLbl.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
                _dragLbl.Dock = DockStyle.Fill;
                _dragLbl.AutoEllipsis = true;
                _dragLbl.TextAlign = ContentAlignment.MiddleCenter;
                _dragLbl.Cursor = Cursors.Hand;
                _dragChip.Controls.Add(_dragLbl);

                AttachDragOutHandlers(_dragChip);
                AttachDragOutHandlers(_dragLbl);
                _btnFlow.Controls.Add(_dragChip);

                if (!isEphemeral || !isClipUpdated)
                {
                    string copyLabel = isEphemeral ? "Copy Clean File" : "Copy File";
                    int copyWidth = isEphemeral ? S(126) : S(90);
                    _btnCopy = UiTheme.CreateButton(copyLabel, UiTheme.SurfaceAlt, copyWidth, S(32));
                    _btnCopy.Margin = new Padding(0, 0, S(6), 0);
                    _btnCopy.Click += delegate
                    {
                        if (_onCopyFile != null)
                        {
                            _onCopyFile(_result.OutputPath);
                            _btnCopy.Text = "Copied!";
                        }
                    };
                    _btnFlow.Controls.Add(_btnCopy);
                }

                if (!isEphemeral)
                {
                    string sub = (_config != null && !string.IsNullOrEmpty(_config.OutputSubfolderName))
                        ? _config.OutputSubfolderName
                        : "cleaned";
                    string folderLabel = (_result != null && _result.ReplacedInPlace)
                        ? "Show in Folder"
                        : ("Open " + sub + "\\");
                    _btnFolder = UiTheme.CreateButton(folderLabel, UiTheme.SurfaceAlt, S(118), S(32));
                    _btnFolder.Margin = new Padding(0, 0, S(6), 0);
                    _btnFolder.Click += delegate
                    {
                        try
                        {
                            System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + _result.OutputPath + "\"");
                        }
                        catch
                        {
                        }
                    };
                    _btnFlow.Controls.Add(_btnFolder);
                }
            }

            _btnClose = UiTheme.CreateButton("Close", UiTheme.SurfaceAlt, S(82), S(32));
            _btnClose.Margin = Padding.Empty;
            _btnClose.Click += delegate { Close(); };
            _btnFlow.Controls.Add(_btnClose);

            _bottom.Controls.Add(_chkAlwaysDiff, 0, 0);
            _bottom.Controls.Add(_btnFlow, 1, 0);

            // Middle content: Removed Metadata ListView + Transforms/Signals textbox
            _middle = new TableLayoutPanel();
            _middle.Dock = DockStyle.Fill;
            _middle.ColumnCount = 1;
            _middle.RowCount = 2;
            _middle.Padding = new Padding(S(12));
            _middle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _middle.RowStyles.Add(new RowStyle(SizeType.Percent, 68f));
            _middle.RowStyles.Add(new RowStyle(SizeType.Percent, 32f));

            _listView = new ListView();
            _listView.Dock = DockStyle.Fill;
            _listView.View = View.Details;
            _listView.FullRowSelect = true;
            _listView.GridLines = true;
            _listView.BorderStyle = BorderStyle.FixedSingle;
            _listView.Margin = new Padding(0, 0, 0, S(8));
            _listView.Columns.Add("Category", S(130));
            _listView.Columns.Add("Tag / Field Removed", S(190));
            _listView.Columns.Add("Original Value (Before)", S(360));
            _listView.SizeChanged += delegate { ResizeListViewColumns(); };

            if (_result.BeforeReport != null && _result.BeforeReport.Entries.Count > 0)
            {
                for (int i = 0; i < _result.BeforeReport.Entries.Count; i++)
                {
                    MetadataEntry e = _result.BeforeReport.Entries[i];
                    ListViewItem item = new ListViewItem(e.Category);
                    item.SubItems.Add(e.Key);
                    item.SubItems.Add(e.Value);
                    item.Tag = e.IsSensitive ? "sensitive" : "normal";
                    _listView.Items.Add(item);
                }
            }
            else
            {
                ListViewItem empty = new ListViewItem("Clean");
                empty.SubItems.Add("No metadata found");
                empty.SubItems.Add("File contained 0 inspectable metadata fields before sanitization.");
                empty.Tag = "clean";
                _listView.Items.Add(empty);
            }

            _summaryBox = new TextBox();
            _summaryBox.Dock = DockStyle.Fill;
            _summaryBox.Multiline = true;
            _summaryBox.ReadOnly = true;
            _summaryBox.TabStop = false;
            _summaryBox.WordWrap = true;
            _summaryBox.ScrollBars = ScrollBars.Vertical;
            _summaryBox.BorderStyle = BorderStyle.FixedSingle;
            _summaryBox.Font = new Font("Consolas", 8.75f);
            _summaryBox.Margin = Padding.Empty;

            StringBuilder sb = new StringBuilder();
            if (isEphemeral && isClipUpdated)
            {
                sb.AppendLine("Output: Clipboard updated — ready to paste (Ctrl+V); original file untouched and temporary copy auto-deleted on expiry.");
            }
            else if (isEphemeral && !isClipUpdated)
            {
                sb.AppendLine("Output: Preview only — clipboard STILL holds original file. Click 'Copy Clean File' or drag below to use the sanitized copy.");
            }
            else if (_isFileResult)
            {
                sb.AppendLine("Output: " + _result.OutputPath);
            }
            sb.AppendLine("Applied Pipeline:");
            for (int i = 0; i < _result.AppliedTransforms.Count; i++)
            {
                sb.AppendLine("  [+] " + _result.AppliedTransforms[i]);
            }
            if (_result.WatermarkBefore != null && _result.WatermarkBefore.Signals.Count > 0)
            {
                sb.AppendLine("Watermark / Provenance Signals:");
                for (int i = 0; i < _result.WatermarkBefore.Signals.Count; i++)
                {
                    WatermarkSignal sig = _result.WatermarkBefore.Signals[i];
                    sb.AppendLine(string.Format("  [!] {0} ({1}): {2}", sig.Source, sig.Confidence, sig.Detail));
                }
            }
            _summaryBox.Text = sb.ToString();

            _middle.Controls.Add(_listView, 0, 0);
            _middle.Controls.Add(_summaryBox, 0, 1);

            Controls.Add(_middle);
            Controls.Add(_bottom);
            Controls.Add(_header);

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int targetW = Math.Min(S(740), wa.Width - S(40));
            int targetH = Math.Min(S(560), wa.Height - S(40));
            ClientSize = new Size(Math.Max(S(560), targetW), Math.Max(S(420), targetH));

            int minW = (_isFileResult && !isEphemeral) ? S(640) : ((_isFileResult && isEphemeral && !isClipUpdated) ? S(580) : S(520));
            minW = Math.Min(minW, wa.Width - S(40));
            MinimumSize = new Size(minW, Math.Min(S(440), wa.Height - S(40)));
        }

        private void ResizeListViewColumns()
        {
            if (_resizingColumns || _listView == null || _listView.IsDisposed || _listView.Columns.Count < 3)
            {
                return;
            }
            int avail = _listView.ClientSize.Width - S(4);
            if (avail < S(180))
            {
                return;
            }
            _resizingColumns = true;
            try
            {
                int c0 = Math.Max(S(95), (int)Math.Round(avail * 0.20));
                int c1 = Math.Max(S(140), (int)Math.Round(avail * 0.28));
                int c2 = Math.Max(S(140), avail - c0 - c1);
                _listView.Columns[0].Width = c0;
                _listView.Columns[1].Width = c1;
                _listView.Columns[2].Width = c2;
            }
            finally
            {
                _resizingColumns = false;
            }
        }

        private void AttachDragOutHandlers(Control ctrl)
        {
            ctrl.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    _dragStartPoint = e.Location;
                    _dragPending = true;
                }
            };
            ctrl.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (_dragPending && (e.Button & MouseButtons.Left) == MouseButtons.Left)
                {
                    if (Math.Abs(e.X - _dragStartPoint.X) > 4 || Math.Abs(e.Y - _dragStartPoint.Y) > 4)
                    {
                        _dragPending = false;
                        StartFileDragOut();
                    }
                }
            };
            ctrl.MouseUp += delegate { _dragPending = false; };
        }

        private void StartFileDragOut()
        {
            if (!_isFileResult || !File.Exists(_result.OutputPath))
            {
                return;
            }
            DataObject data = new DataObject(DataFormats.FileDrop, new string[] { _result.OutputPath });
            DoDragDrop(data, DragDropEffects.Copy);
        }
    }
}
