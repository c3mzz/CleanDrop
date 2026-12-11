using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using CleanDrop.Config;
using CleanDrop.Sanitizer;

namespace CleanDrop.UI
{
    public class DropZoneForm : Form
    {
        private readonly Func<AppConfig> _getConfig;
        private readonly Action<bool> _onToggleDiff;
        private readonly Action<bool> _onToggleTopMost;
        private readonly Action _onOpenSettings;
        private readonly Action<string, SanitizePreset> _onCleanFileRequested;
        private readonly Action<string> _onCopyFile;
        private readonly Action<SanitizeResult> _onOpenDiff;
        private readonly Action<bool> _onToggleDarkMode;

        private ToolTip _toolTip;
        private TableLayoutPanel _topBar;
        private Label _lblClipStatus;
        private Button _btnTheme;
        private Button _btnPinTop;
        private Button _btnSettings;

        private TableLayoutPanel _bodyLayout;
        private Panel _dropPanel;
        private TableLayoutPanel _dropInner;
        private Label _lblDropTitle;
        private Label _lblDropSub;
        private Button _btnBrowse;

        private TableLayoutPanel _optionsRow;
        private Label _lblPreset;
        private ComboBox _presetCombo;
        private CheckBox _chkAlwaysDiff;

        private Panel _actionHost;
        private TableLayoutPanel _choiceBar;
        private Button _btnMetaChoice;
        private Button _btnStealthChoice;

        private TableLayoutPanel _readyBar;
        private Label _lblReadyTitle;
        private Panel _dragTile;
        private Label _dragTileLabel;
        private Button _btnCopyClean;
        private Button _btnOpenFolder;
        private Button _btnViewDiff;

        private string _pendingChoicePath;
        private SanitizeResult _lastResult;
        private Point _dragStartPoint;
        private bool _dragPending;
        private bool _allowRealClose;
        private bool _syncingConfig;

        public DropZoneForm(
            Func<AppConfig> getConfig,
            Action<bool> onToggleDiff,
            Action<bool> onToggleTopMost,
            Action onOpenSettings,
            Action<string, SanitizePreset> onCleanFileRequested,
            Action<string> onCopyFile,
            Action<SanitizeResult> onOpenDiff)
            : this(getConfig, onToggleDiff, onToggleTopMost, onOpenSettings,
                onCleanFileRequested, onCopyFile, onOpenDiff, null)
        {
        }

        public DropZoneForm(
            Func<AppConfig> getConfig,
            Action<bool> onToggleDiff,
            Action<bool> onToggleTopMost,
            Action onOpenSettings,
            Action<string, SanitizePreset> onCleanFileRequested,
            Action<string> onCopyFile,
            Action<SanitizeResult> onOpenDiff,
            Action<bool> onToggleDarkMode)
        {
            _getConfig = getConfig;
            _onToggleDiff = onToggleDiff;
            _onToggleTopMost = onToggleTopMost;
            _onOpenSettings = onOpenSettings;
            _onCleanFileRequested = onCleanFileRequested;
            _onCopyFile = onCopyFile;
            _onOpenDiff = onOpenDiff;
            _onToggleDarkMode = onToggleDarkMode;

            InitializeLayout();
            SyncFromConfig();
            ApplyTheme();
        }

        public void AllowRealClose()
        {
            _allowRealClose = true;
        }

        public void ApplyTheme()
        {
            if (IsDisposed) return;

            UiTheme.ApplyFormTheme(this);

            _topBar.BackColor = UiTheme.Surface;
            _btnTheme.Text = UiTheme.IsDarkMode ? "Light" : "Dark";
            _toolTip.SetToolTip(_btnTheme, UiTheme.IsDarkMode ? "Switch to Light Mode" : "Switch to Dark Mode");
            UiTheme.ApplyButtonStyle(_btnTheme, UiTheme.SurfaceAlt);
            UiTheme.ApplyButtonStyle(_btnPinTop, TopMost ? UiTheme.Accent : UiTheme.SurfaceAlt);
            UiTheme.ApplyButtonStyle(_btnSettings, UiTheme.SurfaceAlt);

            _bodyLayout.BackColor = UiTheme.Bg;
            _dropPanel.BackColor = UiTheme.SurfaceAlt;
            _dropInner.BackColor = UiTheme.SurfaceAlt;
            _lblDropTitle.ForeColor = UiTheme.Text;
            _lblDropSub.ForeColor = UiTheme.Muted;
            UiTheme.ApplyButtonStyle(_btnBrowse, UiTheme.Surface);

            _optionsRow.BackColor = UiTheme.Bg;
            _lblPreset.ForeColor = UiTheme.Muted;
            _presetCombo.BackColor = UiTheme.Surface;
            _presetCombo.ForeColor = UiTheme.Text;
            _chkAlwaysDiff.ForeColor = UiTheme.Text;
            _chkAlwaysDiff.BackColor = UiTheme.Bg;

            _actionHost.BackColor = UiTheme.Bg;
            _choiceBar.BackColor = UiTheme.Surface;
            UiTheme.ApplyButtonStyle(_btnMetaChoice, UiTheme.SurfaceAlt);
            UiTheme.ApplyButtonStyle(_btnStealthChoice, UiTheme.Accent);

            _readyBar.BackColor = UiTheme.Surface;
            _lblReadyTitle.ForeColor = UiTheme.Success;
            _dragTile.BackColor = UiTheme.Accent;
            _dragTileLabel.ForeColor = UiTheme.AccentFore;
            UiTheme.ApplyButtonStyle(_btnCopyClean, UiTheme.SurfaceAlt);
            UiTheme.ApplyButtonStyle(_btnOpenFolder, UiTheme.SurfaceAlt);
            UiTheme.ApplyButtonStyle(_btnViewDiff, UiTheme.SurfaceAlt);

            _dropPanel.Invalidate();
            Invalidate(true);
        }

        public void SyncFromConfig()
        {
            if (IsDisposed) return;
            AppConfig cfg = _getConfig();
            _syncingConfig = true;
            try
            {
                TopMost = cfg.DropZoneAlwaysOnTop;
                _btnPinTop.Text = TopMost ? "Pinned" : "Float";
                UiTheme.ApplyButtonStyle(_btnPinTop, TopMost ? UiTheme.Accent : UiTheme.SurfaceAlt);
                _btnTheme.Text = UiTheme.IsDarkMode ? "Light" : "Dark";
                _presetCombo.SelectedIndex = cfg.DefaultDropPreset == SanitizePreset.Stealth ? 0 : 1;
                _chkAlwaysDiff.Checked = cfg.ShowDiffAfterClean;

                string sub = string.IsNullOrEmpty(cfg.OutputSubfolderName) ? "cleaned" : cfg.OutputSubfolderName;
                if (_lastResult != null && _lastResult.ReplacedInPlace)
                {
                    _btnOpenFolder.Text = "Show in Folder";
                }
                else
                {
                    _btnOpenFolder.Text = "Open " + sub + "\\";
                }
                UpdateDropSubLabel();
            }
            finally
            {
                _syncingConfig = false;
            }
        }

        private SanitizePreset GetSelectedPreset()
        {
            return (_presetCombo != null && _presetCombo.SelectedIndex == 0)
                ? SanitizePreset.Stealth
                : SanitizePreset.MetadataOnly;
        }

        private void UpdateDropSubLabel()
        {
            if (IsDisposed || !string.IsNullOrEmpty(_pendingChoicePath))
            {
                return;
            }

            AppConfig cfg = _getConfig();
            string sub = (cfg != null && !string.IsNullOrEmpty(cfg.OutputSubfolderName))
                ? cfg.OutputSubfolderName
                : "cleaned";
            SanitizePreset activePreset = GetSelectedPreset();
            bool replaceActive = ImageSanitizer.ShouldReplaceInPlace(cfg, activePreset);
            bool replacePdf = ImageSanitizer.ShouldReplaceInPlace(cfg, SanitizePreset.MetadataOnly);

            if (activePreset == SanitizePreset.MetadataOnly)
            {
                if (replaceActive)
                {
                    _lblDropSub.Text = "Supports JPG, PNG, BMP, GIF, TIFF, PDF\nReplaces original file in-place (Metadata Only / PDF)";
                }
                else
                {
                    _lblDropSub.Text = string.Format("Supports JPG, PNG, BMP, GIF, TIFF, PDF\nSaved to subfolder '{0}\\' (original name kept)", sub);
                }
            }
            else
            {
                if (replaceActive)
                {
                    _lblDropSub.Text = "Supports JPG, PNG, BMP, GIF, TIFF, PDF\nReplaces original file in-place (Stealth)";
                }
                else if (replacePdf)
                {
                    _lblDropSub.Text = string.Format("Supports JPG, PNG, BMP, GIF, TIFF, PDF\nStealth saves to '{0}\\' (PDF replaces in-place)", sub);
                }
                else
                {
                    _lblDropSub.Text = string.Format("Supports JPG, PNG, BMP, GIF, TIFF, PDF\nSaved to subfolder '{0}\\' (original name kept)", sub);
                }
            }
        }

        public void UpdateClipboardStatus(string text, Color accent)
        {
            if (IsDisposed) return;
            _lblClipStatus.Text = text;
            _lblClipStatus.ForeColor = accent;
            _toolTip.SetToolTip(_lblClipStatus, text);
        }

        public void LoadFileForChoice(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return;
            }
            _pendingChoicePath = filePath;
            MetadataReport meta = MetadataInspector.InspectFile(filePath);
            string fileName = Path.GetFileName(filePath);
            _lblDropTitle.Text = fileName;
            _toolTip.SetToolTip(_lblDropTitle, filePath);

            AppConfig cfg = _getConfig();
            string sub = (cfg != null && !string.IsNullOrEmpty(cfg.OutputSubfolderName)) ? cfg.OutputSubfolderName : "cleaned";
            bool metaInPlace = ImageSanitizer.ShouldReplaceInPlace(cfg, SanitizePreset.MetadataOnly);
            bool stealthInPlace = ImageSanitizer.ShouldReplaceInPlace(cfg, SanitizePreset.Stealth);
            string targetDesc;
            if (metaInPlace && stealthInPlace)
            {
                targetDesc = "Choose how to clean (replaces original in-place):";
            }
            else if (metaInPlace)
            {
                targetDesc = string.Format("Choose how to clean (Metadata/PDF in-place, Stealth -> '{0}\\'):", sub);
            }
            else if (stealthInPlace)
            {
                targetDesc = string.Format("Choose how to clean (Metadata -> '{0}\\', Stealth in-place):", sub);
            }
            else
            {
                targetDesc = string.Format("Choose how to clean into '{0}\\':", sub);
            }
            _lblDropSub.Text = string.Format("{0}  |  {1} metadata tag(s) detected.\n{2}",
                meta.FileType, meta.Entries.Count, targetDesc);
            _choiceBar.Visible = true;
            _readyBar.Visible = false;
            ShowAndFocus();
        }

        public void ShowCleanResult(SanitizeResult result)
        {
            if (result == null || !result.Success)
            {
                if (result != null && !string.IsNullOrEmpty(result.ErrorMessage))
                {
                    _lblDropTitle.Text = "Clean Failed";
                    _lblDropSub.Text = result.ErrorMessage;
                }
                return;
            }

            _pendingChoicePath = null;
            _choiceBar.Visible = false;
            // Do not prematurely dispose previous _lastResult; an open DiffForm may still be viewing it.
            _lastResult = result;

            string fileName = Path.GetFileName(result.OutputPath);
            int beforeCount = result.BeforeReport != null ? result.BeforeReport.Entries.Count : 0;
            int afterCount = result.AfterReport != null ? result.AfterReport.Entries.Count : 0;
            string sub = _getConfig().OutputSubfolderName;
            if (string.IsNullOrEmpty(sub)) sub = "cleaned";

            _lblDropTitle.Text = "Drop Image or PDF Here";
            _toolTip.SetToolTip(_lblDropTitle, string.Empty);
            UpdateDropSubLabel();

            string readyText = result.WasAlreadyClean
                ? string.Format("Already clean: {0} (0 metadata tags)", fileName)
                : string.Format("Ready: {0}  ({1} -> {2} tags)", fileName, beforeCount, afterCount);
            _lblReadyTitle.Text = readyText;
            _toolTip.SetToolTip(_lblReadyTitle, readyText);
            _dragTileLabel.Text = "Drag '" + fileName + "' to Website";
            _toolTip.SetToolTip(_dragTileLabel, result.OutputPath);
            _btnCopyClean.Text = "Copy File";
            _btnOpenFolder.Text = result.ReplacedInPlace ? "Show in Folder" : ("Open " + sub + "\\");
            _readyBar.Visible = true;
        }

        public void ShowAndFocus()
        {
            if (!Visible)
            {
                Show();
            }
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }
            BringToFront();
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowRealClose && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            base.OnFormClosing(e);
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
            Text = "CleanDrop";
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;

            _toolTip = new ToolTip();

            // Top bar (responsive TableLayoutPanel)
            _topBar = new TableLayoutPanel();
            _topBar.Dock = DockStyle.Top;
            _topBar.AutoSize = true;
            _topBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _topBar.ColumnCount = 4;
            _topBar.RowCount = 1;
            _topBar.Padding = new Padding(S(10), S(8), S(10), S(8));
            _topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _topBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _lblClipStatus = new Label();
            _lblClipStatus.Text = "Clipboard Guard: Idle";
            _lblClipStatus.ForeColor = UiTheme.Muted;
            _lblClipStatus.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _lblClipStatus.AutoSize = false;
            _lblClipStatus.AutoEllipsis = true;
            _lblClipStatus.Dock = DockStyle.Fill;
            _lblClipStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblClipStatus.Margin = new Padding(0, 0, S(8), 0);

            _btnTheme = UiTheme.CreateButton("Light", UiTheme.SurfaceAlt, S(58), S(28));
            _btnTheme.Margin = new Padding(0, 0, S(6), 0);
            _btnTheme.Click += delegate
            {
                bool nextDark = !UiTheme.IsDarkMode;
                if (_onToggleDarkMode != null)
                {
                    _onToggleDarkMode(nextDark);
                }
                else
                {
                    UiTheme.SetDarkMode(nextDark);
                    ApplyTheme();
                }
            };

            _btnPinTop = UiTheme.CreateButton("Pinned", UiTheme.Accent, S(66), S(28));
            _btnPinTop.Margin = new Padding(0, 0, S(6), 0);
            _btnPinTop.Click += delegate
            {
                bool next = !TopMost;
                TopMost = next;
                _btnPinTop.Text = next ? "Pinned" : "Float";
                UiTheme.ApplyButtonStyle(_btnPinTop, next ? UiTheme.Accent : UiTheme.SurfaceAlt);
                if (_onToggleTopMost != null) _onToggleTopMost(next);
            };

            _btnSettings = UiTheme.CreateButton("Settings", UiTheme.SurfaceAlt, S(76), S(28));
            _btnSettings.Margin = Padding.Empty;
            _btnSettings.Click += delegate
            {
                if (_onOpenSettings != null) _onOpenSettings();
            };

            _topBar.Controls.Add(_lblClipStatus, 0, 0);
            _topBar.Controls.Add(_btnTheme, 1, 0);
            _topBar.Controls.Add(_btnPinTop, 2, 0);
            _topBar.Controls.Add(_btnSettings, 3, 0);

            // Body container
            _bodyLayout = new TableLayoutPanel();
            _bodyLayout.Dock = DockStyle.Fill;
            _bodyLayout.ColumnCount = 1;
            _bodyLayout.RowCount = 3;
            _bodyLayout.Padding = new Padding(S(14), S(12), S(14), S(12));
            _bodyLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _bodyLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            _bodyLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _bodyLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Drop panel
            _dropPanel = new Panel();
            _dropPanel.Dock = DockStyle.Fill;
            _dropPanel.MinimumSize = new Size(0, S(156));
            _dropPanel.Padding = new Padding(S(6));
            _dropPanel.Margin = Padding.Empty;
            _dropPanel.AllowDrop = true;
            _dropPanel.Paint += OnDropPanelPaint;
            _dropPanel.DragEnter += OnDropDragEnter;
            _dropPanel.DragDrop += OnDropDragDrop;

            _dropInner = new TableLayoutPanel();
            _dropInner.Dock = DockStyle.Fill;
            _dropInner.ColumnCount = 1;
            _dropInner.RowCount = 5;
            _dropInner.Padding = new Padding(S(12), S(8), S(12), S(8));
            _dropInner.AllowDrop = true;
            _dropInner.DragEnter += OnDropDragEnter;
            _dropInner.DragDrop += OnDropDragDrop;
            _dropInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _dropInner.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            _dropInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _dropInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _dropInner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _dropInner.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

            _lblDropTitle = new Label();
            _lblDropTitle.Text = "Drop Image or PDF Here";
            _lblDropTitle.Font = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            _lblDropTitle.TextAlign = ContentAlignment.MiddleCenter;
            _lblDropTitle.AutoSize = false;
            _lblDropTitle.AutoEllipsis = true;
            _lblDropTitle.Dock = DockStyle.Fill;
            _lblDropTitle.Height = S(26);
            _lblDropTitle.Margin = new Padding(0, 0, 0, S(4));
            _lblDropTitle.AllowDrop = true;
            _lblDropTitle.DragEnter += OnDropDragEnter;
            _lblDropTitle.DragDrop += OnDropDragDrop;

            _lblDropSub = new Label();
            _lblDropSub.Text = "Supports JPG, PNG, BMP, GIF, TIFF, PDF\nSaved to subfolder 'cleaned\\' (original name kept)";
            _lblDropSub.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            _lblDropSub.TextAlign = ContentAlignment.MiddleCenter;
            _lblDropSub.AutoSize = true;
            _lblDropSub.Dock = DockStyle.Fill;
            _lblDropSub.Margin = new Padding(0, 0, 0, S(10));
            _lblDropSub.AllowDrop = true;
            _lblDropSub.DragEnter += OnDropDragEnter;
            _lblDropSub.DragDrop += OnDropDragDrop;

            _btnBrowse = UiTheme.CreateButton("Browse File...", UiTheme.Surface, S(132), S(32));
            _btnBrowse.Anchor = AnchorStyles.None;
            _btnBrowse.Margin = Padding.Empty;
            _btnBrowse.Click += OnBrowseClicked;

            _dropInner.Controls.Add(_lblDropTitle, 0, 1);
            _dropInner.Controls.Add(_lblDropSub, 0, 2);
            _dropInner.Controls.Add(_btnBrowse, 0, 3);
            _dropPanel.Controls.Add(_dropInner);

            // Options row
            _optionsRow = new TableLayoutPanel();
            _optionsRow.Dock = DockStyle.Fill;
            _optionsRow.AutoSize = true;
            _optionsRow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _optionsRow.ColumnCount = 3;
            _optionsRow.RowCount = 1;
            _optionsRow.Margin = new Padding(0, S(10), 0, S(8));
            _optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _optionsRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _optionsRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _lblPreset = UiTheme.CreateLabel("Preset:", UiTheme.Muted, 9f, FontStyle.Regular);
            _lblPreset.Anchor = AnchorStyles.Left;
            _lblPreset.Margin = new Padding(0, S(3), S(8), 0);

            _presetCombo = new ComboBox();
            _presetCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _presetCombo.Dock = DockStyle.Fill;
            _presetCombo.Margin = new Padding(0, 0, S(12), 0);
            _presetCombo.Items.Add("Stealth (Anti-Fingerprint)");
            _presetCombo.Items.Add("Metadata Only (Fast)");
            _presetCombo.SelectedIndex = 0;
            _presetCombo.SelectedIndexChanged += delegate
            {
                if (!_syncingConfig)
                {
                    UpdateDropSubLabel();
                }
            };

            _chkAlwaysDiff = new CheckBox();
            _chkAlwaysDiff.Text = "Show Diff";
            _chkAlwaysDiff.AutoSize = true;
            _chkAlwaysDiff.Anchor = AnchorStyles.Right;
            _chkAlwaysDiff.Margin = new Padding(0, S(2), 0, 0);
            _chkAlwaysDiff.CheckedChanged += delegate
            {
                if (!_syncingConfig && _onToggleDiff != null)
                {
                    _onToggleDiff(_chkAlwaysDiff.Checked);
                }
            };

            _optionsRow.Controls.Add(_lblPreset, 0, 0);
            _optionsRow.Controls.Add(_presetCombo, 1, 0);
            _optionsRow.Controls.Add(_chkAlwaysDiff, 2, 0);

            // Action area host (holds _choiceBar or _readyBar)
            _actionHost = new Panel();
            _actionHost.Dock = DockStyle.Fill;
            _actionHost.AutoSize = true;
            _actionHost.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _actionHost.Margin = Padding.Empty;

            // File-choice bar (shown for --open right-click)
            _choiceBar = new TableLayoutPanel();
            _choiceBar.Dock = DockStyle.Top;
            _choiceBar.AutoSize = true;
            _choiceBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _choiceBar.ColumnCount = 2;
            _choiceBar.RowCount = 1;
            _choiceBar.Padding = new Padding(S(10));
            _choiceBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _choiceBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _choiceBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _choiceBar.Visible = false;

            _btnMetaChoice = UiTheme.CreateButton("Clean Metadata Only", UiTheme.SurfaceAlt, S(170), S(36));
            _btnMetaChoice.Dock = DockStyle.Fill;
            _btnMetaChoice.Margin = new Padding(0, 0, S(6), 0);
            _btnMetaChoice.Click += delegate
            {
                if (!string.IsNullOrEmpty(_pendingChoicePath) && _onCleanFileRequested != null)
                {
                    _onCleanFileRequested(_pendingChoicePath, SanitizePreset.MetadataOnly);
                }
            };

            _btnStealthChoice = UiTheme.CreateButton("Clean Stealth", UiTheme.Accent, S(170), S(36));
            _btnStealthChoice.Dock = DockStyle.Fill;
            _btnStealthChoice.Margin = new Padding(S(6), 0, 0, 0);
            _btnStealthChoice.Click += delegate
            {
                if (!string.IsNullOrEmpty(_pendingChoicePath) && _onCleanFileRequested != null)
                {
                    _onCleanFileRequested(_pendingChoicePath, SanitizePreset.Stealth);
                }
            };

            _choiceBar.Controls.Add(_btnMetaChoice, 0, 0);
            _choiceBar.Controls.Add(_btnStealthChoice, 1, 0);

            // Ready bar (draggable cleaned file chip for websites)
            _readyBar = new TableLayoutPanel();
            _readyBar.Dock = DockStyle.Top;
            _readyBar.AutoSize = true;
            _readyBar.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            _readyBar.ColumnCount = 1;
            _readyBar.RowCount = 3;
            _readyBar.Padding = new Padding(S(10));
            _readyBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _readyBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _readyBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _readyBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _readyBar.Visible = false;

            _lblReadyTitle = new Label();
            _lblReadyTitle.Text = "Ready";
            _lblReadyTitle.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            _lblReadyTitle.AutoSize = false;
            _lblReadyTitle.AutoEllipsis = true;
            _lblReadyTitle.Dock = DockStyle.Fill;
            _lblReadyTitle.Height = S(20);
            _lblReadyTitle.Margin = new Padding(0, 0, 0, S(6));

            _dragTile = new Panel();
            _dragTile.Dock = DockStyle.Fill;
            _dragTile.Height = S(34);
            _dragTile.Margin = new Padding(0, 0, 0, S(8));
            _dragTile.Cursor = Cursors.Hand;

            _dragTileLabel = new Label();
            _dragTileLabel.Text = "Drag Clean File to Website";
            _dragTileLabel.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            _dragTileLabel.Dock = DockStyle.Fill;
            _dragTileLabel.AutoEllipsis = true;
            _dragTileLabel.TextAlign = ContentAlignment.MiddleCenter;
            _dragTileLabel.Cursor = Cursors.Hand;
            _dragTile.Controls.Add(_dragTileLabel);
            AttachDragOutHandlers(_dragTile);
            AttachDragOutHandlers(_dragTileLabel);

            TableLayoutPanel readyButtons = new TableLayoutPanel();
            readyButtons.Dock = DockStyle.Fill;
            readyButtons.AutoSize = true;
            readyButtons.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            readyButtons.ColumnCount = 3;
            readyButtons.RowCount = 1;
            readyButtons.Margin = Padding.Empty;
            readyButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            readyButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34f));
            readyButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            readyButtons.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _btnCopyClean = UiTheme.CreateButton("Copy File", UiTheme.SurfaceAlt, S(110), S(30));
            _btnCopyClean.Dock = DockStyle.Fill;
            _btnCopyClean.Margin = new Padding(0, 0, S(6), 0);
            _btnCopyClean.Click += delegate
            {
                if (_lastResult != null && !string.IsNullOrEmpty(_lastResult.OutputPath) && _onCopyFile != null)
                {
                    _onCopyFile(_lastResult.OutputPath);
                    _btnCopyClean.Text = "Copied!";
                }
            };

            _btnOpenFolder = UiTheme.CreateButton("Open cleaned\\", UiTheme.SurfaceAlt, S(110), S(30));
            _btnOpenFolder.Dock = DockStyle.Fill;
            _btnOpenFolder.Margin = new Padding(0, 0, S(6), 0);
            _btnOpenFolder.Click += delegate
            {
                if (_lastResult != null && !string.IsNullOrEmpty(_lastResult.OutputPath) && File.Exists(_lastResult.OutputPath))
                {
                    try
                    {
                        System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + _lastResult.OutputPath + "\"");
                    }
                    catch
                    {
                    }
                }
            };

            _btnViewDiff = UiTheme.CreateButton("View Diff", UiTheme.SurfaceAlt, S(110), S(30));
            _btnViewDiff.Dock = DockStyle.Fill;
            _btnViewDiff.Margin = Padding.Empty;
            _btnViewDiff.Click += delegate
            {
                if (_lastResult != null && _onOpenDiff != null)
                {
                    _onOpenDiff(_lastResult);
                }
            };

            readyButtons.Controls.Add(_btnCopyClean, 0, 0);
            readyButtons.Controls.Add(_btnOpenFolder, 1, 0);
            readyButtons.Controls.Add(_btnViewDiff, 2, 0);

            _readyBar.Controls.Add(_lblReadyTitle, 0, 0);
            _readyBar.Controls.Add(_dragTile, 0, 1);
            _readyBar.Controls.Add(readyButtons, 0, 2);

            _actionHost.Controls.Add(_readyBar);
            _actionHost.Controls.Add(_choiceBar);

            _bodyLayout.Controls.Add(_dropPanel, 0, 0);
            _bodyLayout.Controls.Add(_optionsRow, 0, 1);
            _bodyLayout.Controls.Add(_actionHost, 0, 2);

            Controls.Add(_bodyLayout);
            Controls.Add(_topBar);

            ClientSize = new Size(S(480), S(430));
            MinimumSize = Size;
        }

        private void OnDropPanelPaint(object sender, PaintEventArgs e)
        {
            using (Pen p = new Pen(UiTheme.Border, 2f))
            {
                p.DashStyle = DashStyle.Dash;
                e.Graphics.DrawRectangle(p, 2, 2, _dropPanel.Width - 5, _dropPanel.Height - 5);
            }
        }

        private void OnDropDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (HasAnySupportedFile(files))
                {
                    e.Effect = DragDropEffects.Copy;
                    return;
                }
            }
            e.Effect = DragDropEffects.None;
        }

        private void OnDropDragDrop(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0 || _onCleanFileRequested == null)
            {
                return;
            }
            SanitizePreset preset = _presetCombo.SelectedIndex == 0 ? SanitizePreset.Stealth : SanitizePreset.MetadataOnly;
            for (int i = 0; i < files.Length; i++)
            {
                if (IsSupportedFile(files[i]))
                {
                    _onCleanFileRequested(files[i], preset);
                }
            }
        }

        private void OnBrowseClicked(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "Supported Files|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.pdf|All Files|*.*";
                ofd.Multiselect = true;
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    SanitizePreset preset = _presetCombo.SelectedIndex == 0 ? SanitizePreset.Stealth : SanitizePreset.MetadataOnly;
                    for (int i = 0; i < ofd.FileNames.Length; i++)
                    {
                        if (IsSupportedFile(ofd.FileNames[i]) && _onCleanFileRequested != null)
                        {
                            _onCleanFileRequested(ofd.FileNames[i], preset);
                        }
                    }
                }
            }
        }

        private static bool HasAnySupportedFile(string[] files)
        {
            if (files == null) return false;
            for (int i = 0; i < files.Length; i++)
            {
                if (IsSupportedFile(files[i])) return true;
            }
            return false;
        }

        private static bool IsSupportedFile(string path)
        {
            return ImageSanitizer.IsSupportedImageExtension(path) || PdfSanitizer.IsPdfExtension(path);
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
                        if (_lastResult != null && !string.IsNullOrEmpty(_lastResult.OutputPath) && File.Exists(_lastResult.OutputPath))
                        {
                            DataObject data = new DataObject(DataFormats.FileDrop, new string[] { _lastResult.OutputPath });
                            DoDragDrop(data, DragDropEffects.Copy);
                        }
                    }
                }
            };
            ctrl.MouseUp += delegate { _dragPending = false; };
        }
    }
}
