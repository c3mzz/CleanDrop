using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using CleanDrop.Config;

namespace CleanDrop.UI
{
    public class SettingsForm : Form
    {
        private readonly AppConfig _working;
        private readonly string _baseDir;
        private readonly string _logPath;

        private readonly List<Label> _normalLabels = new List<Label>();
        private readonly List<ComboBox> _combos = new List<ComboBox>();
        private readonly List<NumericUpDown> _numerics = new List<NumericUpDown>();
        private readonly List<CheckBox> _normalChecks = new List<CheckBox>();
        private readonly List<Panel> _surfaceCards = new List<Panel>();

        private CleanTabControl _tabs;
        private TabPage _tabClip;
        private TabPage _tabSan;
        private TabPage _tabInt;

        // Tab 1: Clipboard Guard
        private ComboBox _cmbExpiryMode;
        private NumericUpDown _numTimeoutSec;
        private NumericUpDown _numPasteGraceMs;
        private NumericUpDown _numPasteFallbackSec;
        private NumericUpDown _numMaxPastes;
        private CheckBox _chkDryRun;
        private Label _lblWinVNote;
        private bool _winVEnabled;

        // Tab 2: File & Image Sanitizer
        private ComboBox _cmbImageGuardMode;
        private ComboBox _cmbDefaultDropPreset;
        private CheckBox _chkReplaceInPlaceMeta;
        private CheckBox _chkReplaceInPlaceStealth;
        private CheckBox _chkForceReencodeMeta;
        private CheckBox _chkContextMenuInPlace;
        private CheckBox _chkShowDiff;
        private CheckBox _chkDropTopMost;
        private TextBox _txtSubfolder;

        private CheckBox _chkNoise;
        private NumericUpDown _numNoiseStrength;
        private CheckBox _chkColorShift;
        private NumericUpDown _numHueDeg;
        private NumericUpDown _numSatPct;
        private CheckBox _chkBorderCrop;
        private NumericUpDown _numBorderPx;
        private CheckBox _chkMicroRotate;
        private NumericUpDown _numRotateDeg;
        private CheckBox _chkResize;
        private NumericUpDown _numResizePct;
        private NumericUpDown _numJpegQuality;

        private CheckBox _chkDetProv;
        private CheckBox _chkDetLsb;
        private CheckBox _chkDetTiled;
        private CheckBox _chkDetCorner;

        // Tab 3: Integrations & Appearance
        private CheckBox _chkDarkMode;
        private CheckBox _chkStartup;
        private CheckBox _chkContextMenu;
        private Label _lblMenuNote;
        private Button _btnOpenDir;
        private Button _btnOpenLog;

        // Bottom buttons
        private Panel _bottomBar;
        private Button _btnSave;
        private Button _btnCancel;

        public AppConfig ResultConfig
        {
            get { return _working; }
        }

        public SettingsForm(AppConfig current, string baseDir, string logPath)
        {
            _working = current.Clone();
            _baseDir = baseDir;
            _logPath = logPath;
            InitializeLayout();
            LoadValues();
            ApplyTheme();
        }

        public void ApplyTheme()
        {
            if (IsDisposed) return;

            UiTheme.ApplyFormTheme(this);

            _tabs.BackColor = UiTheme.Bg;
            _tabClip.BackColor = UiTheme.Bg;
            _tabSan.BackColor = UiTheme.Bg;
            _tabInt.BackColor = UiTheme.Bg;

            for (int i = 0; i < _normalLabels.Count; i++)
            {
                _normalLabels[i].ForeColor = UiTheme.Text;
            }
            for (int i = 0; i < _combos.Count; i++)
            {
                _combos[i].BackColor = UiTheme.Surface;
                _combos[i].ForeColor = UiTheme.Text;
            }
            for (int i = 0; i < _numerics.Count; i++)
            {
                _numerics[i].BackColor = UiTheme.Surface;
                _numerics[i].ForeColor = UiTheme.Text;
            }
            for (int i = 0; i < _normalChecks.Count; i++)
            {
                _normalChecks[i].ForeColor = UiTheme.Text;
            }
            for (int i = 0; i < _surfaceCards.Count; i++)
            {
                _surfaceCards[i].BackColor = UiTheme.Surface;
            }

            _chkDryRun.ForeColor = UiTheme.Warning;
            _lblWinVNote.ForeColor = _winVEnabled ? UiTheme.Warning : UiTheme.Success;
            _lblMenuNote.ForeColor = UiTheme.Muted;

            _txtSubfolder.BackColor = UiTheme.Surface;
            _txtSubfolder.ForeColor = UiTheme.Text;

            UiTheme.ApplyButtonStyle(_btnOpenDir, UiTheme.SurfaceAlt);
            UiTheme.ApplyButtonStyle(_btnOpenLog, UiTheme.SurfaceAlt);

            _bottomBar.BackColor = UiTheme.Surface;
            UiTheme.ApplyButtonStyle(_btnSave, UiTheme.Accent);
            UiTheme.ApplyButtonStyle(_btnCancel, UiTheme.SurfaceAlt);

            _tabs.Invalidate();
            Invalidate(true);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            BringToFront();
            Activate();
        }

        private int S(int px)
        {
            return UiTheme.S(this, px);
        }

        private void InitializeLayout()
        {
            AutoScaleMode = AutoScaleMode.None;
            UiTheme.ApplyFormTheme(this);
            Text = "CleanDrop Settings";
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;

            // Bottom action bar
            _bottomBar = new Panel();
            _bottomBar.Dock = DockStyle.Bottom;
            _bottomBar.Height = S(54);
            _bottomBar.Padding = new Padding(S(14), S(10), S(14), S(10));

            FlowLayoutPanel btnFlow = new FlowLayoutPanel();
            btnFlow.Dock = DockStyle.Right;
            btnFlow.AutoSize = true;
            btnFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btnFlow.WrapContents = false;
            btnFlow.FlowDirection = FlowDirection.RightToLeft;
            btnFlow.Margin = Padding.Empty;

            _btnCancel = UiTheme.CreateButton("Cancel", UiTheme.SurfaceAlt, S(108), S(34));
            _btnCancel.Margin = Padding.Empty;
            _btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };

            _btnSave = UiTheme.CreateButton("Save Settings", UiTheme.Accent, S(128), S(34));
            _btnSave.Margin = new Padding(0, 0, S(8), 0);
            _btnSave.Click += OnSaveClicked;

            btnFlow.Controls.Add(_btnCancel);
            btnFlow.Controls.Add(_btnSave);
            _bottomBar.Controls.Add(btnFlow);

            // Tab container with padding around TabControl
            Panel tabHost = new Panel();
            tabHost.Dock = DockStyle.Fill;
            tabHost.Padding = new Padding(S(12), S(12), S(12), S(8));

            _tabs = new CleanTabControl();
            _tabs.Dock = DockStyle.Fill;
            _tabs.Padding = new Point(S(14), S(6));
            _tabs.ItemSize = new Size(0, S(30));

            _tabClip = CreateScrollableTabPage("Clipboard Guard");
            _tabSan = CreateScrollableTabPage("File & Image Sanitizer");
            _tabInt = CreateScrollableTabPage("Integrations & Appearance");

            BuildClipboardTab(_tabClip);
            BuildSanitizerTab(_tabSan);
            BuildIntegrationsTab(_tabInt);

            _tabs.TabPages.Add(_tabClip);
            _tabs.TabPages.Add(_tabSan);
            _tabs.TabPages.Add(_tabInt);
            tabHost.Controls.Add(_tabs);

            Controls.Add(tabHost);
            Controls.Add(_bottomBar);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int targetW = Math.Min(S(600), wa.Width - S(40));
            int targetH = Math.Min(S(640), wa.Height - S(40));
            ClientSize = new Size(Math.Max(S(500), targetW), Math.Max(S(420), targetH));
            MinimumSize = new Size(Math.Min(S(520), wa.Width - S(40)), Math.Min(S(420), wa.Height - S(40)));
        }

        private TabPage CreateScrollableTabPage(string title)
        {
            TabPage page = new TabPage(title);
            page.AutoScroll = true;
            page.Padding = new Padding(S(12));
            return page;
        }

        private TableLayoutPanel CreateFormGrid()
        {
            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Top;
            grid.AutoSize = true;
            grid.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grid.ColumnCount = 2;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
            grid.Margin = Padding.Empty;
            return grid;
        }

        private void AddRowPair(TableLayoutPanel grid, Control left, Control right, int bottomGap)
        {
            int row = grid.RowCount;
            grid.RowCount = row + 1;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            left.Anchor = AnchorStyles.Left;
            left.Margin = new Padding(0, S(4), S(10), S(bottomGap));
            grid.Controls.Add(left, 0, row);

            if (right != null)
            {
                right.Margin = new Padding(0, S(2), 0, S(bottomGap));
                grid.Controls.Add(right, 1, row);
            }
        }

        private void AddFullWidthRow(TableLayoutPanel grid, Control ctrl, int topGap, int bottomGap)
        {
            int row = grid.RowCount;
            grid.RowCount = row + 1;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            ctrl.Margin = new Padding(0, S(topGap), 0, S(bottomGap));
            grid.Controls.Add(ctrl, 0, row);
            grid.SetColumnSpan(ctrl, 2);
        }

        private void BuildClipboardTab(TabPage page)
        {
            TableLayoutPanel grid = CreateFormGrid();

            _cmbExpiryMode = CreateCombo(new string[]
            {
                "Mode 1: N-Second Timeout",
                "Mode 2: Expire After Paste",
                "Disabled"
            });
            _cmbExpiryMode.Dock = DockStyle.Fill;
            AddRowPair(grid, CreateFieldLabel("Expiry Mode:"), _cmbExpiryMode, 8);

            _numTimeoutSec = CreateNumeric(1, 86400, 0, 110);
            AddRowPair(grid, CreateFieldLabel("Mode 1 Timeout (seconds):"), _numTimeoutSec, 8);

            _numPasteGraceMs = CreateNumeric(50, 5000, 0, 110);
            AddRowPair(grid, CreateFieldLabel("Mode 2 Paste Grace Delay (ms):"), _numPasteGraceMs, 8);

            _numPasteFallbackSec = CreateNumeric(0, 86400, 0, 110);
            AddRowPair(grid, CreateFieldLabel("Mode 2 Fallback Timeout (s, 0=off):"), _numPasteFallbackSec, 8);

            _numMaxPastes = CreateNumeric(1, 20, 0, 110);
            AddRowPair(grid, CreateFieldLabel("Max Pastes Before Wipe:"), _numMaxPastes, 10);

            _chkDryRun = new CheckBox();
            _chkDryRun.Text = "Dry-Run Mode (log expiry && previews without wiping clipboard)";
            _chkDryRun.AutoSize = true;
            _chkDryRun.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkDryRun, 4, 12);

            _winVEnabled = StartupManager.IsWindowsClipboardHistoryEnabled();
            Panel winVCard = CreateNoteCard(
                _winVEnabled
                    ? "Note: Windows Clipboard History (Win+V) is currently ENABLED. CleanDrop tags its own sanitized images to skip Win+V, but raw text copied from other apps may still be stored by Windows unless Win+V is disabled in Windows Settings."
                    : "Windows Clipboard History (Win+V) is OFF. Clipboard wipes cannot be recovered from Win+V history.",
                out _lblWinVNote);
            AddFullWidthRow(grid, winVCard, 2, 6);

            page.Controls.Add(grid);
        }

        private void BuildSanitizerTab(TabPage page)
        {
            TableLayoutPanel grid = CreateFormGrid();

            _cmbImageGuardMode = CreateCombo(new string[]
            {
                "Warn & Ask Before Cleaning (Default)",
                "Auto-Sanitize Copied Images",
                "Off"
            });
            _cmbImageGuardMode.Dock = DockStyle.Fill;
            AddRowPair(grid, CreateFieldLabel("Clipboard Image Guard:"), _cmbImageGuardMode, 8);

            _cmbDefaultDropPreset = CreateCombo(new string[]
            {
                "Stealth (Anti-Fingerprint)",
                "Metadata Only (Fast)"
            });
            _cmbDefaultDropPreset.Dock = DockStyle.Fill;
            AddRowPair(grid, CreateFieldLabel("Default Drop Preset:"), _cmbDefaultDropPreset, 8);

            _txtSubfolder = new TextBox();
            _txtSubfolder.Dock = DockStyle.Fill;
            AddRowPair(grid, CreateFieldLabel("Output Subfolder Name:"), _txtSubfolder, 8);

            _chkReplaceInPlaceMeta = CreateCheck("Replace original file in-place (Metadata Only / PDF)");
            _chkReplaceInPlaceMeta.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkReplaceInPlaceMeta, 2, 4);

            _chkReplaceInPlaceStealth = CreateCheck("Replace original file in-place (Stealth)");
            _chkReplaceInPlaceStealth.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkReplaceInPlaceStealth, 0, 4);

            _chkForceReencodeMeta = CreateCheck("Force re-encode && replace even when 0 metadata tags found");
            _chkForceReencodeMeta.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkForceReencodeMeta, 0, 4);

            _chkContextMenuInPlace = CreateCheck("Right-click 'Clean Metadata' replaces original file by default");
            _chkContextMenuInPlace.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkContextMenuInPlace, 0, 4);

            _chkShowDiff = CreateCheck("Always show Before/After Diff window after cleaning");
            _chkShowDiff.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkShowDiff, 0, 4);

            _chkDropTopMost = CreateCheck("Keep Drop Zone window always on top");
            _chkDropTopMost.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkDropTopMost, 0, 10);

            // Stealth transforms
            _chkNoise = CreateCheck("Subtle Pixel Noise (±):");
            _numNoiseStrength = CreateNumeric(0, 8, 0, 86);
            AddRowPair(grid, _chkNoise, _numNoiseStrength, 6);

            _numJpegQuality = CreateNumeric(70, 100, 0, 86);
            AddRowPair(grid, CreateFieldLabel("JPEG Output Quality (70-100):"), _numJpegQuality, 6);

            _chkColorShift = CreateCheck("Color Shift (Hue° / Sat%):");
            FlowLayoutPanel colorFlow = new FlowLayoutPanel();
            colorFlow.AutoSize = true;
            colorFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            colorFlow.WrapContents = false;
            colorFlow.Dock = DockStyle.Fill;
            colorFlow.Margin = Padding.Empty;

            _numHueDeg = CreateNumeric(0, 5, 1, 76);
            _numHueDeg.Increment = 0.2m;
            _numHueDeg.Margin = new Padding(0, 0, S(8), 0);

            _numSatPct = CreateNumeric(0, 10, 1, 76);
            _numSatPct.Increment = 0.5m;
            _numSatPct.Margin = Padding.Empty;

            colorFlow.Controls.Add(_numHueDeg);
            colorFlow.Controls.Add(_numSatPct);
            AddRowPair(grid, _chkColorShift, colorFlow, 6);

            _chkBorderCrop = CreateCheck("Border Crop (px per edge):");
            _numBorderPx = CreateNumeric(0, 10, 0, 86);
            AddRowPair(grid, _chkBorderCrop, _numBorderPx, 6);

            _chkMicroRotate = CreateCheck("Micro-Rotate (< 1° max):");
            _numRotateDeg = CreateNumeric(0.05m, 0.95m, 2, 86);
            _numRotateDeg.Increment = 0.05m;
            AddRowPair(grid, _chkMicroRotate, _numRotateDeg, 6);

            _chkResize = CreateCheck("Resize Adjust (%):");
            _numResizePct = CreateNumeric(50, 100, 0, 86);
            AddRowPair(grid, _chkResize, _numResizePct, 10);

            // Watermark detectors (wrapping FlowLayoutPanel — never clips or overlaps)
            Label lblDet = CreateFieldLabel("Watermark Detectors:");
            FlowLayoutPanel detFlow = new FlowLayoutPanel();
            detFlow.AutoSize = true;
            detFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            detFlow.WrapContents = true;
            detFlow.Dock = DockStyle.Fill;

            _chkDetProv = CreateCheck("Provenance/AI");
            _chkDetProv.Margin = new Padding(0, S(2), S(12), S(4));
            _chkDetLsb = CreateCheck("LSB");
            _chkDetLsb.Margin = new Padding(0, S(2), S(12), S(4));
            _chkDetTiled = CreateCheck("Tiled");
            _chkDetTiled.Margin = new Padding(0, S(2), S(12), S(4));
            _chkDetCorner = CreateCheck("Corner");
            _chkDetCorner.Margin = new Padding(0, S(2), 0, S(4));

            detFlow.Controls.Add(_chkDetProv);
            detFlow.Controls.Add(_chkDetLsb);
            detFlow.Controls.Add(_chkDetTiled);
            detFlow.Controls.Add(_chkDetCorner);

            AddRowPair(grid, lblDet, detFlow, 6);

            page.Controls.Add(grid);
        }

        private void BuildIntegrationsTab(TabPage page)
        {
            TableLayoutPanel grid = CreateFormGrid();

            _chkDarkMode = CreateCheck("Dark Mode (use dark theme across CleanDrop windows and tray menu)");
            _chkDarkMode.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkDarkMode, 2, 10);

            _chkStartup = CreateCheck("Start CleanDrop automatically with Windows (HKCU Run)");
            _chkStartup.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkStartup, 0, 8);

            _chkContextMenu = CreateCheck("Add 'CleanDrop' to File Explorer right-click menu (HKCU)");
            _chkContextMenu.Dock = DockStyle.Fill;
            AddFullWidthRow(grid, _chkContextMenu, 0, 10);

            Panel menuCard = CreateNoteCard(
                "Right-click menu adds 3 choices on JPG, PNG, BMP, GIF, TIFF, and PDF files: Clean Metadata Only, Clean Stealth, or Open in CleanDrop. On Windows 11, per-user shell menus appear under 'Show more options' (Shift+Right-click).",
                out _lblMenuNote);
            AddFullWidthRow(grid, menuCard, 0, 14);

            FlowLayoutPanel actionFlow = new FlowLayoutPanel();
            actionFlow.AutoSize = true;
            actionFlow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            actionFlow.WrapContents = true;
            actionFlow.Dock = DockStyle.Fill;

            _btnOpenDir = UiTheme.CreateButton("Open App / Config Folder", UiTheme.SurfaceAlt, S(200), S(34));
            _btnOpenDir.Margin = new Padding(0, 0, S(10), S(6));
            _btnOpenDir.Click += delegate
            {
                try { Process.Start("explorer.exe", _baseDir); } catch { }
            };

            _btnOpenLog = UiTheme.CreateButton("Open Audit Log", UiTheme.SurfaceAlt, S(156), S(34));
            _btnOpenLog.Margin = new Padding(0, 0, 0, S(6));
            _btnOpenLog.Click += delegate
            {
                try
                {
                    if (File.Exists(_logPath)) Process.Start("notepad.exe", _logPath);
                    else MessageBox.Show(this, "No audit log created yet.", "CleanDrop", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch { }
            };

            actionFlow.Controls.Add(_btnOpenDir);
            actionFlow.Controls.Add(_btnOpenLog);
            AddFullWidthRow(grid, actionFlow, 0, 6);

            page.Controls.Add(grid);
        }

        private Panel CreateNoteCard(string text, out Label noteLabel)
        {
            Panel card = new Panel();
            card.Dock = DockStyle.Fill;
            card.AutoSize = true;
            card.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            card.Padding = new Padding(S(10));
            _surfaceCards.Add(card);

            Label lbl = new Label();
            lbl.Text = text;
            lbl.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            lbl.AutoSize = true;
            lbl.Dock = DockStyle.Top;
            lbl.MaximumSize = new Size(S(460), 0);
            card.Controls.Add(lbl);

            card.SizeChanged += delegate
            {
                int avail = card.ClientSize.Width - card.Padding.Horizontal;
                if (avail > S(80) && lbl.MaximumSize.Width != avail)
                {
                    lbl.MaximumSize = new Size(avail, 0);
                }
            };

            noteLabel = lbl;
            return card;
        }

        private Label CreateFieldLabel(string text)
        {
            Label l = UiTheme.CreateLabel(text, UiTheme.Text, 9f, FontStyle.Regular);
            _normalLabels.Add(l);
            return l;
        }

        private ComboBox CreateCombo(string[] items)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            for (int i = 0; i < items.Length; i++) c.Items.Add(items[i]);
            _combos.Add(c);
            return c;
        }

        private NumericUpDown CreateNumeric(decimal min, decimal max, int decimals, int widthPx)
        {
            NumericUpDown n = new NumericUpDown();
            n.Width = S(widthPx);
            n.Minimum = min;
            n.Maximum = max;
            n.DecimalPlaces = decimals;
            n.Anchor = AnchorStyles.Left;
            _numerics.Add(n);
            return n;
        }

        private CheckBox CreateCheck(string text)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            _normalChecks.Add(c);
            return c;
        }

        private static decimal ClampDecimal(decimal val, decimal min, decimal max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        private void LoadValues()
        {
            int expiryIdx = (int)_working.ExpiryMode;
            _cmbExpiryMode.SelectedIndex = (expiryIdx >= 0 && expiryIdx < _cmbExpiryMode.Items.Count) ? expiryIdx : 0;
            _numTimeoutSec.Value = ClampDecimal(_working.TimeoutSeconds, _numTimeoutSec.Minimum, _numTimeoutSec.Maximum);
            _numPasteGraceMs.Value = ClampDecimal(_working.PasteGraceDelayMs, _numPasteGraceMs.Minimum, _numPasteGraceMs.Maximum);
            _numPasteFallbackSec.Value = ClampDecimal(_working.PasteFallbackTimeoutSeconds, _numPasteFallbackSec.Minimum, _numPasteFallbackSec.Maximum);
            _numMaxPastes.Value = ClampDecimal(_working.MaxPastesBeforeExpire, _numMaxPastes.Minimum, _numMaxPastes.Maximum);
            _chkDryRun.Checked = _working.DryRun;

            int imgGuardIdx = (int)_working.ImageGuardMode;
            _cmbImageGuardMode.SelectedIndex = (imgGuardIdx >= 0 && imgGuardIdx < _cmbImageGuardMode.Items.Count) ? imgGuardIdx : 0;
            _cmbDefaultDropPreset.SelectedIndex = _working.DefaultDropPreset == SanitizePreset.Stealth ? 0 : 1;
            _txtSubfolder.Text = _working.OutputSubfolderName;
            _chkReplaceInPlaceMeta.Checked = _working.ReplaceInPlaceMetadata;
            _chkReplaceInPlaceStealth.Checked = _working.ReplaceInPlaceStealth;
            _chkForceReencodeMeta.Checked = _working.ForceReencodeMetadata;
            _chkContextMenuInPlace.Checked = _working.ContextMenuReplaceInPlace;
            _chkShowDiff.Checked = _working.ShowDiffAfterClean;
            _chkDropTopMost.Checked = _working.DropZoneAlwaysOnTop;

            _chkNoise.Checked = _working.EnableSubtleNoise;
            _numNoiseStrength.Value = ClampDecimal(_working.NoiseStrength, _numNoiseStrength.Minimum, _numNoiseStrength.Maximum);
            _chkColorShift.Checked = _working.EnableColorShift;
            _numHueDeg.Value = ClampDecimal((decimal)_working.HueShiftMaxDegrees, _numHueDeg.Minimum, _numHueDeg.Maximum);
            _numSatPct.Value = ClampDecimal((decimal)_working.SaturationShiftPercent, _numSatPct.Minimum, _numSatPct.Maximum);
            _chkBorderCrop.Checked = _working.EnableBorderCrop;
            _numBorderPx.Value = ClampDecimal(_working.BorderCropPixels, _numBorderPx.Minimum, _numBorderPx.Maximum);
            _chkMicroRotate.Checked = _working.EnableMicroRotate;
            _numRotateDeg.Value = ClampDecimal((decimal)_working.MicroRotateMaxDegrees, _numRotateDeg.Minimum, _numRotateDeg.Maximum);
            _chkResize.Checked = _working.EnableResizeAdjust;
            _numResizePct.Value = ClampDecimal(_working.ResizePercent, _numResizePct.Minimum, _numResizePct.Maximum);
            _numJpegQuality.Value = ClampDecimal(_working.JpegQuality, _numJpegQuality.Minimum, _numJpegQuality.Maximum);

            _chkDetProv.Checked = _working.DetectProvenanceMetadata;
            _chkDetLsb.Checked = _working.DetectLsbAnomalies;
            _chkDetTiled.Checked = _working.DetectTiledOverlay;
            _chkDetCorner.Checked = _working.DetectCornerOverlay;

            _chkDarkMode.Checked = _working.DarkMode;
            _chkStartup.Checked = StartupManager.IsEnabled();
            _chkContextMenu.Checked = ContextMenuManager.IsInstalled();
        }

        private void OnSaveClicked(object sender, EventArgs e)
        {
            _working.ExpiryMode = (ClipboardExpiryMode)_cmbExpiryMode.SelectedIndex;
            _working.TimeoutSeconds = (int)_numTimeoutSec.Value;
            _working.PasteGraceDelayMs = (int)_numPasteGraceMs.Value;
            _working.PasteFallbackTimeoutSeconds = (int)_numPasteFallbackSec.Value;
            _working.MaxPastesBeforeExpire = (int)_numMaxPastes.Value;
            _working.DryRun = _chkDryRun.Checked;

            _working.ImageGuardMode = (ClipboardImageGuardMode)_cmbImageGuardMode.SelectedIndex;
            _working.DefaultDropPreset = _cmbDefaultDropPreset.SelectedIndex == 0 ? SanitizePreset.Stealth : SanitizePreset.MetadataOnly;
            _working.OutputSubfolderName = _txtSubfolder.Text;
            _working.ReplaceInPlaceMetadata = _chkReplaceInPlaceMeta.Checked;
            _working.ReplaceInPlaceStealth = _chkReplaceInPlaceStealth.Checked;
            _working.ForceReencodeMetadata = _chkForceReencodeMeta.Checked;
            _working.ContextMenuReplaceInPlace = _chkContextMenuInPlace.Checked;
            _working.ShowDiffAfterClean = _chkShowDiff.Checked;
            _working.DropZoneAlwaysOnTop = _chkDropTopMost.Checked;

            _working.EnableSubtleNoise = _chkNoise.Checked;
            _working.NoiseStrength = (int)_numNoiseStrength.Value;
            _working.EnableColorShift = _chkColorShift.Checked;
            _working.HueShiftMaxDegrees = (double)_numHueDeg.Value;
            _working.SaturationShiftPercent = (double)_numSatPct.Value;
            _working.EnableBorderCrop = _chkBorderCrop.Checked;
            _working.BorderCropPixels = (int)_numBorderPx.Value;
            _working.EnableMicroRotate = _chkMicroRotate.Checked;
            _working.MicroRotateMaxDegrees = (double)_numRotateDeg.Value;
            _working.EnableResizeAdjust = _chkResize.Checked;
            _working.ResizePercent = (int)_numResizePct.Value;
            _working.JpegQuality = (int)_numJpegQuality.Value;

            _working.DetectProvenanceMetadata = _chkDetProv.Checked;
            _working.DetectLsbAnomalies = _chkDetLsb.Checked;
            _working.DetectTiledOverlay = _chkDetTiled.Checked;
            _working.DetectCornerOverlay = _chkDetCorner.Checked;

            _working.DarkMode = _chkDarkMode.Checked;

            _working.Validate();

            StartupManager.SetEnabled(_chkStartup.Checked);
            if (_chkContextMenu.Checked)
            {
                ContextMenuManager.Install();
            }
            else if (ContextMenuManager.IsInstalled())
            {
                ContextMenuManager.Uninstall();
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        private class CleanTabControl : TabControl
        {
            public CleanTabControl()
            {
                SetStyle(ControlStyles.UserPaint |
                         ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.DoubleBuffer |
                         ControlStyles.ResizeRedraw, true);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                using (SolidBrush bgBrush = new SolidBrush(UiTheme.Bg))
                {
                    g.FillRectangle(bgBrush, ClientRectangle);
                }

                Rectangle pageArea = DisplayRectangle;
                Rectangle borderRect = new Rectangle(
                    Math.Max(0, pageArea.Left - 1),
                    Math.Max(0, pageArea.Top - 1),
                    Math.Min(ClientRectangle.Width - 1, pageArea.Width + 1),
                    Math.Min(ClientRectangle.Height - 1, pageArea.Height + 1));

                using (Pen borderPen = new Pen(UiTheme.Border, 1f))
                {
                    g.DrawRectangle(borderPen, borderRect);
                }

                for (int i = 0; i < TabCount; i++)
                {
                    Rectangle r = GetTabRect(i);
                    bool selected = (i == SelectedIndex);

                    Rectangle fillRect = selected
                        ? new Rectangle(r.Left, r.Top, r.Width, r.Height + 2)
                        : new Rectangle(r.Left, r.Top + 2, r.Width, Math.Max(1, r.Height - 2));

                    using (SolidBrush tabBrush = new SolidBrush(selected ? UiTheme.Surface : UiTheme.SurfaceAlt))
                    {
                        g.FillRectangle(tabBrush, fillRect);
                    }

                    using (Pen borderPen = new Pen(UiTheme.Border, 1f))
                    {
                        g.DrawLine(borderPen, fillRect.Left, fillRect.Top, fillRect.Right - 1, fillRect.Top);
                        g.DrawLine(borderPen, fillRect.Left, fillRect.Top, fillRect.Left, fillRect.Bottom - 1);
                        g.DrawLine(borderPen, fillRect.Right - 1, fillRect.Top, fillRect.Right - 1, fillRect.Bottom - 1);
                    }

                    if (selected)
                    {
                        int accentH = Math.Max(2, UiTheme.S(this, 3));
                        using (SolidBrush accentBrush = new SolidBrush(UiTheme.Accent))
                        {
                            g.FillRectangle(accentBrush, new Rectangle(fillRect.Left + 1, fillRect.Top, Math.Max(1, fillRect.Width - 2), accentH));
                        }
                    }

                    Font drawFont = selected ? new Font(Font, FontStyle.Bold) : Font;
                    try
                    {
                        TextRenderer.DrawText(
                            g,
                            TabPages[i].Text,
                            drawFont,
                            fillRect,
                            selected ? UiTheme.Text : UiTheme.Muted,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    }
                    finally
                    {
                        if (selected)
                        {
                            drawFont.Dispose();
                        }
                    }
                }
            }
        }
    }
}
