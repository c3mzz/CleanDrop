using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CleanDrop.ClipboardGuard;
using CleanDrop.Config;
using CleanDrop.Sanitizer;

namespace CleanDrop.UI
{
    public class TrayApp : ApplicationContext
    {
        public const string IpcPipeName = "CleanDrop_IPC_Pipe";

        private readonly ConfigStore _configStore;
        private readonly AuditLogger _logger;
        private readonly ClipboardMonitor _clipboardMonitor;
        private readonly PasteHook _pasteHook;
        private readonly ExpiryController _expiryController;
        private readonly Control _uiMarshal;
        private readonly List<DiffForm> _openDiffForms;
        private readonly object _recentCleanLock;
        private readonly HashSet<string> _recentlyCleanedSignatures;
        private readonly Dictionary<string, int> _pinnedStagingDirs;
        private string _activeClipboardStagingDir;

        private AppConfig _config;
        private NotifyIcon _trayIcon;
        private Icon _currentTrayIcon;
        private string _lastIconKey;

        private DropZoneForm _dropZone;
        private PasteWarningForm _pasteWarning;
        private Thread _ipcThread;
        private volatile bool _exiting;

        // Tray menu items needing live sync
        private ToolStripMenuItem _mnuStatus;
        private ToolStripMenuItem _mnuModeTimeout;
        private ToolStripMenuItem _mnuModePaste;
        private ToolStripMenuItem _mnuModeOff;
        private ToolStripMenuItem _mnuImgWarn;
        private ToolStripMenuItem _mnuImgAuto;
        private ToolStripMenuItem _mnuImgOff;
        private ToolStripMenuItem _mnuDarkMode;
        private ToolStripMenuItem _mnuDryRun;
        private ToolStripMenuItem _mnuAlwaysDiff;
        private ToolStripMenuItem _mnuContextMenu;
        private ToolStripMenuItem _mnuStartup;

        public TrayApp(ConfigStore configStore, AuditLogger logger, string initialCommand, string initialPath)
        {
            _configStore = configStore;
            _logger = logger;
            _config = _configStore.Load();
            _openDiffForms = new List<DiffForm>();
            _recentCleanLock = new object();
            _recentlyCleanedSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _pinnedStagingDirs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            CleanupAllStagingDirs();

            UiTheme.SetDarkMode(_config.DarkMode);

            _uiMarshal = new Control();
            IntPtr h = _uiMarshal.Handle; // Force handle creation on UI thread

            _clipboardMonitor = new ClipboardMonitor();
            _pasteHook = new PasteHook();
            _expiryController = new ExpiryController(_clipboardMonitor, _pasteHook, _logger, _config);

            _clipboardMonitor.ClipboardChanged += OnClipboardChanged;
            _expiryController.StateChanged += RefreshStatusUi;
            _expiryController.ClipboardExpired += OnClipboardExpired;

            InitializeTray();
            InitializeDropZone();
            if (ContextMenuManager.IsInstalled())
            {
                ContextMenuManager.Install();
            }
            StartIpcServer();

            _logger.Log("STARTED", string.Format("Mode={0} Timeout={1}s ImageGuard={2} DryRun={3} DarkMode={4}",
                _config.ExpiryMode, _config.TimeoutSeconds, _config.ImageGuardMode, _config.DryRun, _config.DarkMode));

            RefreshStatusUi();

            if (!string.IsNullOrEmpty(initialCommand))
            {
                HandleIpcCommand(initialCommand + "|" + (initialPath ?? string.Empty));
            }
        }

        private void InitializeTray()
        {
            _trayIcon = new NotifyIcon();
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { _dropZone.ShowAndFocus(); };

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = UiTheme.CreateMenuRenderer();

            _mnuStatus = new ToolStripMenuItem("Status: Idle");
            _mnuStatus.Enabled = false;
            menu.Items.Add(_mnuStatus);
            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem mnuOpenDrop = new ToolStripMenuItem("Open Drop Zone", null, delegate { _dropZone.ShowAndFocus(); });
            mnuOpenDrop.Font = new Font(mnuOpenDrop.Font, FontStyle.Bold);
            menu.Items.Add(mnuOpenDrop);

            menu.Items.Add(new ToolStripMenuItem("Wipe Clipboard Now", null, delegate { _expiryController.WipeNow(); }));
            menu.Items.Add(new ToolStripMenuItem("Keep / Pin Current Item", null, delegate { _expiryController.PinCurrent(); }));

            ToolStripMenuItem mnuPause = new ToolStripMenuItem("Pause Clipboard Guard");
            mnuPause.DropDownItems.Add(new ToolStripMenuItem("Pause for 5 minutes", null, delegate { _expiryController.PauseForMinutes(5); }));
            mnuPause.DropDownItems.Add(new ToolStripMenuItem("Pause for 15 minutes", null, delegate { _expiryController.PauseForMinutes(15); }));
            mnuPause.DropDownItems.Add(new ToolStripMenuItem("Resume Now", null, delegate { _expiryController.Resume(); }));
            menu.Items.Add(mnuPause);

            menu.Items.Add(new ToolStripSeparator());

            // Clipboard Expiry Mode submenu
            ToolStripMenuItem mnuExpiryMode = new ToolStripMenuItem("Clipboard Expiry Mode");
            _mnuModeTimeout = new ToolStripMenuItem("Mode 1: N-Second Timeout", null, delegate { SetExpiryMode(ClipboardExpiryMode.TimeoutSeconds); });
            _mnuModePaste = new ToolStripMenuItem("Mode 2: Expire After Paste", null, delegate { SetExpiryMode(ClipboardExpiryMode.ExpireAfterPaste); });
            _mnuModeOff = new ToolStripMenuItem("Disabled", null, delegate { SetExpiryMode(ClipboardExpiryMode.Disabled); });
            mnuExpiryMode.DropDownItems.Add(_mnuModeTimeout);
            mnuExpiryMode.DropDownItems.Add(_mnuModePaste);
            mnuExpiryMode.DropDownItems.Add(_mnuModeOff);
            menu.Items.Add(mnuExpiryMode);

            // Timeout presets submenu
            ToolStripMenuItem mnuTimeouts = new ToolStripMenuItem("Timeout Duration");
            int[] presets = new int[] { 10, 15, 30, 60, 120 };
            for (int i = 0; i < presets.Length; i++)
            {
                int sec = presets[i];
                mnuTimeouts.DropDownItems.Add(new ToolStripMenuItem(sec + " seconds", null, delegate { SetTimeoutSeconds(sec); }));
            }
            menu.Items.Add(mnuTimeouts);

            // Clipboard Image/File Guard submenu
            ToolStripMenuItem mnuImgGuard = new ToolStripMenuItem("Clipboard Image Guard");
            _mnuImgWarn = new ToolStripMenuItem("Warn & Ask Before Cleaning (Default)", null, delegate { SetImageGuardMode(ClipboardImageGuardMode.WarnAndAsk); });
            _mnuImgAuto = new ToolStripMenuItem("Auto-Sanitize Copied Images & Files", null, delegate { SetImageGuardMode(ClipboardImageGuardMode.AutoSanitize); });
            _mnuImgOff = new ToolStripMenuItem("Off", null, delegate { SetImageGuardMode(ClipboardImageGuardMode.Off); });
            mnuImgGuard.DropDownItems.Add(_mnuImgWarn);
            mnuImgGuard.DropDownItems.Add(_mnuImgAuto);
            mnuImgGuard.DropDownItems.Add(_mnuImgOff);
            menu.Items.Add(mnuImgGuard);

            menu.Items.Add(new ToolStripSeparator());

            _mnuDarkMode = new ToolStripMenuItem("Dark Mode", null, delegate
            {
                SetDarkMode(!_config.DarkMode);
            });
            menu.Items.Add(_mnuDarkMode);

            _mnuAlwaysDiff = new ToolStripMenuItem("Always Show Before/After Diff", null, delegate
            {
                SetAlwaysShowDiff(!_config.ShowDiffAfterClean);
            });
            menu.Items.Add(_mnuAlwaysDiff);

            _mnuDryRun = new ToolStripMenuItem("Dry-Run Mode (Log Only)", null, delegate
            {
                _config.DryRun = !_config.DryRun;
                SaveAndApplyConfig();
                _logger.Log(_config.DryRun ? "DRY_RUN ON" : "DRY_RUN OFF", null);
            });
            menu.Items.Add(_mnuDryRun);

            menu.Items.Add(new ToolStripMenuItem("Settings...", null, delegate { OpenSettings(); }));

            menu.Items.Add(new ToolStripSeparator());

            _mnuContextMenu = new ToolStripMenuItem("Explorer Right-Click Menu", null, delegate
            {
                bool next = !ContextMenuManager.IsInstalled();
                bool ok = next ? ContextMenuManager.Install() : ContextMenuManager.Uninstall();
                _logger.Log(next ? "CONTEXT_MENU_INSTALLED" : "CONTEXT_MENU_REMOVED", "Ok=" + ok);
                SyncMenuChecks();
            });
            menu.Items.Add(_mnuContextMenu);

            _mnuStartup = new ToolStripMenuItem("Run at Windows Startup", null, delegate
            {
                bool next = !StartupManager.IsEnabled();
                bool ok = StartupManager.SetEnabled(next);
                _logger.Log(next ? "STARTUP_AUTORUN ENABLED" : "STARTUP_AUTORUN DISABLED", "Ok=" + ok);
                SyncMenuChecks();
            });
            menu.Items.Add(_mnuStartup);

            menu.Items.Add(new ToolStripMenuItem("Open Audit Log", null, delegate
            {
                try
                {
                    if (File.Exists(_logger.LogPath)) Process.Start("notepad.exe", _logger.LogPath);
                }
                catch { }
            }));

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Exit CleanDrop", null, delegate { ExitApplication(); }));

            menu.Opening += delegate { SyncMenuChecks(); };
            _trayIcon.ContextMenuStrip = menu;
        }

        private void InitializeDropZone()
        {
            _dropZone = new DropZoneForm(
                delegate { return _config; },
                SetAlwaysShowDiff,
                delegate(bool topMost)
                {
                    _config.DropZoneAlwaysOnTop = topMost;
                    _configStore.Save(_config);
                },
                OpenSettings,
                CleanFileAndPresent,
                CopyCleanedFileToClipboard,
                ShowDiffWindow,
                SetDarkMode);
        }

        public static string ClipboardStagingRoot
        {
            get { return Path.Combine(Path.GetTempPath(), "CleanDrop", "clip"); }
        }

        public static bool IsInsideClipboardStaging(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return false;
            }
            try
            {
                string fullFile = Path.GetFullPath(filePath);
                string root = Path.GetFullPath(ClipboardStagingRoot)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return fullFile.StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static string CreateClipboardStagingDir()
        {
            string dir = Path.Combine(ClipboardStagingRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static void TryDeleteDirectoryQuiet(string dirPath)
        {
            if (string.IsNullOrEmpty(dirPath))
            {
                return;
            }
            try
            {
                if (Directory.Exists(dirPath))
                {
                    Directory.Delete(dirPath, true);
                }
            }
            catch
            {
            }
        }

        public static void CleanupAllStagingDirs()
        {
            TryDeleteDirectoryQuiet(ClipboardStagingRoot);
        }

        private void ReleasePreviousClipboardStaging()
        {
            if (!string.IsNullOrEmpty(_activeClipboardStagingDir))
            {
                string prev = _activeClipboardStagingDir;
                _activeClipboardStagingDir = null;
                if (!_pinnedStagingDirs.ContainsKey(prev))
                {
                    TryDeleteDirectoryQuiet(prev);
                }
            }
        }

        private static string GetStagingSessionDirForPath(string filePath)
        {
            if (!IsInsideClipboardStaging(filePath))
            {
                return null;
            }
            try
            {
                string root = Path.GetFullPath(ClipboardStagingRoot)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string cur = Path.GetDirectoryName(Path.GetFullPath(filePath));
                while (!string.IsNullOrEmpty(cur))
                {
                    string parent = Path.GetDirectoryName(cur);
                    if (!string.IsNullOrEmpty(parent) && string.Equals(parent, root, StringComparison.OrdinalIgnoreCase))
                    {
                        return cur;
                    }
                    cur = parent;
                }
            }
            catch
            {
            }
            return null;
        }

        private void PromoteStagingDirForPath(string filePath)
        {
            string sessionDir = GetStagingSessionDirForPath(filePath);
            if (!string.IsNullOrEmpty(sessionDir))
            {
                if (!string.Equals(_activeClipboardStagingDir, sessionDir, StringComparison.OrdinalIgnoreCase))
                {
                    ReleasePreviousClipboardStaging();
                    _activeClipboardStagingDir = sessionDir;
                }
            }
        }

        public static bool IsInsideOutputSubfolder(string filePath, string subfolderName)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return false;
            }
            string sub = string.IsNullOrEmpty(subfolderName) ? "cleaned" : subfolderName.Trim().Trim('\\', '/');
            if (string.IsNullOrEmpty(sub))
            {
                return false;
            }
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (string.IsNullOrEmpty(dir))
                {
                    return false;
                }
                DirectoryInfo di = new DirectoryInfo(dir);
                return string.Equals(di.Name, sub, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static string ComputeFileSignature(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return null;
            }
            try
            {
                string full = Path.GetFullPath(filePath);
                FileInfo fi = new FileInfo(full);
                if (!fi.Exists)
                {
                    return null;
                }
                return full + "|" + fi.LastWriteTimeUtc.Ticks.ToString() + "|" + fi.Length.ToString();
            }
            catch
            {
                return null;
            }
        }

        private void RecordRecentlyCleanedFile(string filePath)
        {
            string sig = ComputeFileSignature(filePath);
            if (string.IsNullOrEmpty(sig))
            {
                return;
            }
            lock (_recentCleanLock)
            {
                if (_recentlyCleanedSignatures.Count > 512)
                {
                    _recentlyCleanedSignatures.Clear();
                }
                _recentlyCleanedSignatures.Add(sig);
            }
        }

        private bool IsRecentlyCleanedFile(string filePath)
        {
            string sig = ComputeFileSignature(filePath);
            if (string.IsNullOrEmpty(sig))
            {
                return false;
            }
            lock (_recentCleanLock)
            {
                return _recentlyCleanedSignatures.Contains(sig);
            }
        }

        public static string[] FilterSupportedClipboardFiles(string[] filePaths, string subfolderName)
        {
            return FilterSupportedClipboardFiles(filePaths, subfolderName, null);
        }

        public static string[] FilterSupportedClipboardFiles(string[] filePaths, string subfolderName, Func<string, bool> isRecentlyCleaned)
        {
            if (filePaths == null || filePaths.Length == 0)
            {
                return new string[0];
            }

            List<string> matched = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < filePaths.Length; i++)
            {
                string p = filePaths[i];
                if (string.IsNullOrEmpty(p) || !File.Exists(p))
                {
                    continue;
                }
                if (!ImageSanitizer.IsSupportedImageExtension(p) && !PdfSanitizer.IsPdfExtension(p))
                {
                    continue;
                }
                if (IsInsideOutputSubfolder(p, subfolderName) || IsInsideClipboardStaging(p))
                {
                    continue;
                }
                if (isRecentlyCleaned != null && isRecentlyCleaned(p))
                {
                    continue;
                }

                string normalized = p;
                try
                {
                    normalized = Path.GetFullPath(p);
                }
                catch
                {
                }

                if (seen.Add(normalized))
                {
                    matched.Add(normalized);
                }
            }

            return matched.ToArray();
        }

        private void OnClipboardChanged(ClipboardSnapshot snap)
        {
            try
            {
                ClosePasteWarning();
                ReleasePreviousClipboardStaging();
                _expiryController.OnClipboardChanged(snap);

                if (_config.ImageGuardMode == ClipboardImageGuardMode.Off)
                {
                    return;
                }

                if (snap.Kind == ClipboardContentKind.Image && snap.ImageClone != null)
                {
                    uint seq = snap.SequenceNumber;
                    Bitmap copy = new Bitmap(snap.ImageClone);
                    ThreadPool.QueueUserWorkItem(delegate
                    {
                        AnalyzeClipboardImageWorker(copy, seq);
                    });
                }
                else if (snap.Kind == ClipboardContentKind.FileDrop && snap.FilePaths != null && snap.FilePaths.Length > 0)
                {
                    string[] supportedFiles = FilterSupportedClipboardFiles(snap.FilePaths, _config.OutputSubfolderName, IsRecentlyCleanedFile);
                    if (supportedFiles.Length > 0)
                    {
                        uint seq = snap.SequenceNumber;
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            AnalyzeClipboardFilesWorker(supportedFiles, seq);
                        });
                    }
                }
            }
            finally
            {
                snap.Dispose();
            }
        }

        private void AnalyzeClipboardImageWorker(Bitmap bmp, uint expectedSeq)
        {
            try
            {
                MetadataReport meta = MetadataInspector.InspectBitmap(bmp);
                WatermarkReport wm = WatermarkDetector.Analyze(bmp, meta, null, _config);
                AppConfig cfgSnapshot = _config.Clone();

                if (cfgSnapshot.ImageGuardMode == ClipboardImageGuardMode.AutoSanitize)
                {
                    SanitizeResult res = ImageSanitizer.SanitizeClipboardBitmap(bmp, cfgSnapshot, cfgSnapshot.DefaultDropPreset);
                    try
                    {
                        _uiMarshal.BeginInvoke(new Action(delegate
                        {
                            bool handedToDiff = false;
                            try
                            {
                                if (_exiting || _clipboardMonitor.CurrentSequenceNumber != expectedSeq)
                                {
                                    return;
                                }

                                if (res.Success && res.OutputBitmap != null && !cfgSnapshot.DryRun)
                                {
                                    if (_clipboardMonitor.SetClipboardImageClean(res.OutputBitmap))
                                    {
                                        res.IsClipboardUpdated = true;
                                        _expiryController.UpdateActiveSummary("Image (Sanitized)");
                                    }
                                    _logger.Log("CLIPBOARD_IMAGE_SANITIZED",
                                        string.Format("Mode=Auto Preset={0} Signals={1}", res.PresetUsed, wm.Signals.Count));
                                }
                                else if (cfgSnapshot.DryRun)
                                {
                                    _logger.Log("CLIPBOARD_IMAGE_SANITIZE [DRY_RUN]",
                                        string.Format("Mode=Auto Preset={0} Signals={1}", res.PresetUsed, wm.Signals.Count));
                                }

                                if (wm.RiskLevel >= WatermarkRiskLevel.Medium)
                                {
                                    _trayIcon.ShowBalloonTip(3500, "CleanDrop Watermark Alert",
                                        "Copied image sanitized, but watermark signals were detected: " + wm.Summary,
                                        ToolTipIcon.Warning);
                                }

                                if (cfgSnapshot.ShowDiffAfterClean && res.Success)
                                {
                                    ShowDiffWindow(res, true);
                                    handedToDiff = true;
                                }
                            }
                            finally
                            {
                                if (!handedToDiff)
                                {
                                    res.Dispose();
                                }
                                bmp.Dispose();
                            }
                        }));
                    }
                    catch
                    {
                        res.Dispose();
                        bmp.Dispose();
                    }
                    return;
                }

                // Warn & Ask mode
                try
                {
                    _uiMarshal.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            if (_exiting || _clipboardMonitor.CurrentSequenceNumber != expectedSeq)
                            {
                                return;
                            }
                            ShowPasteWarningForImage(bmp, meta, wm, expectedSeq);
                        }
                        finally
                        {
                            bmp.Dispose();
                        }
                    }));
                }
                catch
                {
                    bmp.Dispose();
                }
            }
            catch
            {
                bmp.Dispose();
            }
        }

        private void AnalyzeClipboardFilesWorker(string[] filePaths, uint expectedSeq)
        {
            Bitmap previewThumb = null;
            List<SanitizeResult> autoResults = null;

            try
            {
                AppConfig cfgSnapshot = _config.Clone();
                MetadataReport combinedMeta;
                WatermarkReport combinedWm;
                string titleLine;

                InspectFilesForClipboard(filePaths, cfgSnapshot, out combinedMeta, out combinedWm, out previewThumb, out titleLine);

                bool allClean = combinedMeta != null && combinedMeta.Entries.Count == 0 &&
                    (combinedWm == null || combinedWm.RiskLevel == WatermarkRiskLevel.None);
                bool allPdf = true;
                for (int i = 0; i < filePaths.Length; i++)
                {
                    if (!PdfSanitizer.IsPdfExtension(filePaths[i]))
                    {
                        allPdf = false;
                        break;
                    }
                }
                bool effectiveMetadataOnly = (cfgSnapshot.DefaultDropPreset == SanitizePreset.MetadataOnly) || allPdf;
                if (allClean && effectiveMetadataOnly &&
                    (cfgSnapshot.ImageGuardMode == ClipboardImageGuardMode.WarnAndAsk ||
                     ImageSanitizer.ShouldReplaceInPlace(cfgSnapshot, SanitizePreset.MetadataOnly)))
                {
                    if (previewThumb != null)
                    {
                        previewThumb.Dispose();
                        previewThumb = null;
                    }
                    _logger.Log("FILE_ALREADY_CLEAN", string.Format("Source=Clipboard Files={0} Preset={1}",
                        filePaths.Length, allPdf ? SanitizePreset.MetadataOnly : cfgSnapshot.DefaultDropPreset));
                    return;
                }

                if (cfgSnapshot.ImageGuardMode == ClipboardImageGuardMode.AutoSanitize)
                {
                    if (previewThumb != null)
                    {
                        previewThumb.Dispose();
                        previewThumb = null;
                    }

                    autoResults = new List<SanitizeResult>();
                    List<string> cleanedPaths = new List<string>();
                    string stagingDir = null;

                    if (!cfgSnapshot.DryRun)
                    {
                        stagingDir = CreateClipboardStagingDir();
                        for (int i = 0; i < filePaths.Length; i++)
                        {
                            string p = filePaths[i];
                            if (!File.Exists(p))
                            {
                                continue;
                            }
                            SanitizeResult res = ExecuteSanitizeFileForClipboard(p, cfgSnapshot, cfgSnapshot.DefaultDropPreset, stagingDir, i);
                            autoResults.Add(res);
                            if (res.Success && !string.IsNullOrEmpty(res.OutputPath) && File.Exists(res.OutputPath))
                            {
                                cleanedPaths.Add(res.OutputPath);
                            }
                        }
                    }

                    List<SanitizeResult> resultsForUi = autoResults;
                    autoResults = null; // Ownership transferred to BeginInvoke

                    try
                    {
                        _uiMarshal.BeginInvoke(new Action(delegate
                        {
                            List<SanitizeResult> handedToDiff = new List<SanitizeResult>();
                            bool keptStaging = false;
                            try
                            {
                                if (_exiting || _clipboardMonitor.CurrentSequenceNumber != expectedSeq)
                                {
                                    return;
                                }

                                if (!cfgSnapshot.DryRun && cleanedPaths.Count > 0)
                                {
                                    ReleasePreviousClipboardStaging();
                                    _activeClipboardStagingDir = stagingDir;
                                    keptStaging = true;

                                    if (_clipboardMonitor.CopyFilesToClipboard(cleanedPaths.ToArray()))
                                    {
                                        for (int i = 0; i < resultsForUi.Count; i++)
                                        {
                                            if (resultsForUi[i].Success && !string.IsNullOrEmpty(resultsForUi[i].OutputPath))
                                            {
                                                resultsForUi[i].IsClipboardUpdated = true;
                                            }
                                        }
                                        string summary = cleanedPaths.Count == 1
                                            ? string.Format("File ({0}) [Sanitized]", Path.GetFileName(cleanedPaths[0]))
                                            : string.Format("Files ({0}) [Sanitized]", cleanedPaths.Count);
                                        _expiryController.UpdateActiveSummary(summary);
                                    }
                                    _logger.Log("CLIPBOARD_FILE_SANITIZED",
                                        string.Format("Mode=Auto Files={0} Preset={1} Tags={2} Signals={3}",
                                            cleanedPaths.Count, cfgSnapshot.DefaultDropPreset,
                                            combinedMeta.Entries.Count, combinedWm.Signals.Count));
                                }
                                else if (cfgSnapshot.DryRun)
                                {
                                    _logger.Log("CLIPBOARD_FILE_SANITIZE [DRY_RUN]",
                                        string.Format("Mode=Auto Files={0} Preset={1} Tags={2} Signals={3}",
                                            filePaths.Length, cfgSnapshot.DefaultDropPreset,
                                            combinedMeta.Entries.Count, combinedWm.Signals.Count));
                                }

                                for (int i = 0; i < resultsForUi.Count; i++)
                                {
                                    SanitizeResult r = resultsForUi[i];
                                    if (!r.Success)
                                    {
                                        _logger.Log("CLIPBOARD_FILE_CLEAN_FAILED", string.Format("File={0} Error={1}",
                                            AuditLogger.Quote(r.SourcePath), AuditLogger.Quote(r.ErrorMessage)));
                                    }
                                    else if (r.WasAlreadyClean)
                                    {
                                        _logger.Log("FILE_ALREADY_CLEAN", string.Format("File={0} Preset={1} Output=Clipboard",
                                            AuditLogger.Quote(Path.GetFileName(r.SourcePath)),
                                            r.PresetUsed));
                                    }
                                }

                                if (combinedWm.RiskLevel >= WatermarkRiskLevel.Medium)
                                {
                                    _trayIcon.ShowBalloonTip(3500, "CleanDrop Watermark Alert",
                                        "Copied file(s) sanitized, but watermark signals were detected: " + combinedWm.Summary,
                                        ToolTipIcon.Warning);
                                }

                                if (cfgSnapshot.ShowDiffAfterClean && resultsForUi.Count > 0)
                                {
                                    int shown = 0;
                                    for (int i = 0; i < resultsForUi.Count && shown < 3; i++)
                                    {
                                        if (resultsForUi[i].Success && !resultsForUi[i].WasAlreadyClean)
                                        {
                                            ShowDiffWindow(resultsForUi[i], true, keptStaging ? stagingDir : null);
                                            handedToDiff.Add(resultsForUi[i]);
                                            shown++;
                                        }
                                    }
                                }
                            }
                            finally
                            {
                                if (!keptStaging && !string.IsNullOrEmpty(stagingDir))
                                {
                                    TryDeleteDirectoryQuiet(stagingDir);
                                }
                                for (int i = 0; i < resultsForUi.Count; i++)
                                {
                                    if (!handedToDiff.Contains(resultsForUi[i]))
                                    {
                                        resultsForUi[i].Dispose();
                                    }
                                }
                            }
                        }));
                    }
                    catch
                    {
                        if (!string.IsNullOrEmpty(stagingDir))
                        {
                            TryDeleteDirectoryQuiet(stagingDir);
                        }
                        for (int i = 0; i < resultsForUi.Count; i++)
                        {
                            resultsForUi[i].Dispose();
                        }
                    }
                    return;
                }

                // Warn & Ask mode
                Bitmap thumbForUi = previewThumb;
                previewThumb = null; // Ownership transferred to BeginInvoke
                try
                {
                    _uiMarshal.BeginInvoke(new Action(delegate
                    {
                        try
                        {
                            if (_exiting || _clipboardMonitor.CurrentSequenceNumber != expectedSeq)
                            {
                                return;
                            }
                            ShowPasteWarningForFiles(filePaths, titleLine, thumbForUi, combinedMeta, combinedWm, expectedSeq);
                        }
                        finally
                        {
                            if (thumbForUi != null)
                            {
                                thumbForUi.Dispose();
                            }
                        }
                    }));
                }
                catch
                {
                    if (thumbForUi != null)
                    {
                        thumbForUi.Dispose();
                    }
                }
            }
            catch
            {
                if (previewThumb != null)
                {
                    previewThumb.Dispose();
                }
                if (autoResults != null)
                {
                    for (int i = 0; i < autoResults.Count; i++)
                    {
                        autoResults[i].Dispose();
                    }
                }
            }
        }

        private static void InspectFilesForClipboard(
            string[] filePaths,
            AppConfig cfg,
            out MetadataReport combinedMeta,
            out WatermarkReport combinedWm,
            out Bitmap previewThumb,
            out string titleLine)
        {
            previewThumb = null;

            if (filePaths.Length == 1)
            {
                string path = filePaths[0];
                titleLine = "Copied File: " + Path.GetFileName(path);
                combinedMeta = MetadataInspector.InspectFile(path);

                byte[] rawBytes = TryReadFileBytes(path);
                if (ImageSanitizer.IsSupportedImageExtension(path) && rawBytes != null)
                {
                    Bitmap decoded = TryDecodeBitmap(rawBytes);
                    if (decoded != null)
                    {
                        try
                        {
                            combinedWm = WatermarkDetector.Analyze(decoded, combinedMeta, rawBytes, cfg);
                            previewThumb = CreateThumbnailCopy(decoded, 180);
                        }
                        finally
                        {
                            decoded.Dispose();
                        }
                        return;
                    }
                }

                combinedWm = WatermarkDetector.Analyze(null, combinedMeta, rawBytes, cfg);
                return;
            }

            // Multiple copied files
            titleLine = string.Format("Copied {0} Files ({1}, ...)", filePaths.Length, Path.GetFileName(filePaths[0]));
            combinedMeta = new MetadataReport();
            combinedMeta.FileType = string.Format("{0} Files", filePaths.Length);
            combinedWm = new WatermarkReport();
            WatermarkRiskLevel maxRisk = WatermarkRiskLevel.None;

            for (int i = 0; i < filePaths.Length; i++)
            {
                string path = filePaths[i];
                string fileName = Path.GetFileName(path);
                MetadataReport fm = MetadataInspector.InspectFile(path);
                combinedMeta.FileSizeBytes += fm.FileSizeBytes;
                if (fm.HasGps) combinedMeta.HasGps = true;
                if (fm.HasCameraInfo) combinedMeta.HasCameraInfo = true;
                if (fm.HasAuthorOrSoftware) combinedMeta.HasAuthorOrSoftware = true;
                if (fm.HasAiOrProvenanceTag) combinedMeta.HasAiOrProvenanceTag = true;
                if (fm.IsEncryptedPdf) combinedMeta.IsEncryptedPdf = true;

                for (int e = 0; e < fm.Entries.Count; e++)
                {
                    MetadataEntry entry = fm.Entries[e];
                    combinedMeta.Entries.Add(new MetadataEntry(
                        entry.Category,
                        fileName + " / " + entry.Key,
                        entry.Value,
                        entry.IsSensitive));
                }

                byte[] rawBytes = TryReadFileBytes(path);
                WatermarkReport fw;
                if (ImageSanitizer.IsSupportedImageExtension(path) && rawBytes != null)
                {
                    Bitmap decoded = TryDecodeBitmap(rawBytes);
                    if (decoded != null)
                    {
                        try
                        {
                            fw = WatermarkDetector.Analyze(decoded, fm, rawBytes, cfg);
                            if (previewThumb == null)
                            {
                                previewThumb = CreateThumbnailCopy(decoded, 180);
                            }
                        }
                        finally
                        {
                            decoded.Dispose();
                        }
                    }
                    else
                    {
                        fw = WatermarkDetector.Analyze(null, fm, rawBytes, cfg);
                    }
                }
                else
                {
                    fw = WatermarkDetector.Analyze(null, fm, rawBytes, cfg);
                }

                if (fw.RiskLevel > maxRisk)
                {
                    maxRisk = fw.RiskLevel;
                }
                for (int s = 0; s < fw.Signals.Count; s++)
                {
                    WatermarkSignal sig = fw.Signals[s];
                    combinedWm.Signals.Add(new WatermarkSignal(
                        sig.Source,
                        sig.Confidence,
                        fileName + ": " + sig.Detail));
                }
            }

            combinedWm.RiskLevel = maxRisk;
            if (combinedWm.Signals.Count == 0)
            {
                combinedWm.Summary = "No watermark or provenance signals detected.";
            }
            else
            {
                combinedWm.Summary = string.Format("{0} signal(s) detected (Risk: {1}).",
                    combinedWm.Signals.Count, combinedWm.RiskLevel);
            }
        }

        private static byte[] TryReadFileBytes(string path)
        {
            try
            {
                return File.ReadAllBytes(path);
            }
            catch
            {
                return null;
            }
        }

        private static Bitmap TryDecodeBitmap(byte[] rawBytes)
        {
            if (rawBytes == null || rawBytes.Length == 0)
            {
                return null;
            }
            try
            {
                using (MemoryStream ms = new MemoryStream(rawBytes))
                using (Image img = Image.FromStream(ms, false, false))
                {
                    return new Bitmap(img);
                }
            }
            catch
            {
                return null;
            }
        }

        private static Bitmap CreateThumbnailCopy(Bitmap src, int maxDim)
        {
            if (src == null || src.Width <= 0 || src.Height <= 0)
            {
                return null;
            }
            try
            {
                double scale = Math.Min(1.0, (double)maxDim / Math.Max(src.Width, src.Height));
                int tw = Math.Max(1, (int)Math.Round(src.Width * scale));
                int th = Math.Max(1, (int)Math.Round(src.Height * scale));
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

        private static SanitizeResult ExecuteSanitizeFileForClipboard(string filePath, AppConfig cfg, SanitizePreset preset, string stagingDir, int index)
        {
            string fileName = Path.GetFileName(filePath);
            string target = Path.Combine(stagingDir, fileName);
            if (File.Exists(target))
            {
                string sub = Path.Combine(stagingDir, index.ToString());
                Directory.CreateDirectory(sub);
                target = Path.Combine(sub, fileName);
            }
            if (PdfSanitizer.IsPdfExtension(filePath))
            {
                return PdfSanitizer.SanitizeFile(filePath, cfg, target);
            }
            return ImageSanitizer.SanitizeFile(filePath, cfg, preset, target);
        }

        private void ShowPasteWarningForImage(Bitmap bmp, MetadataReport meta, WatermarkReport wm, uint seq)
        {
            ClosePasteWarning();
            Bitmap retained = new Bitmap(bmp);
            bool retainedDisposed = false;
            Action disposeRetained = delegate
            {
                if (!retainedDisposed)
                {
                    retainedDisposed = true;
                    retained.Dispose();
                }
            };

            _pasteWarning = new PasteWarningForm(
                retained,
                meta,
                wm,
                _config.DefaultDropPreset,
                delegate(SanitizePreset preset)
                {
                    SanitizeResult res = null;
                    bool handedToDiff = false;
                    try
                    {
                        res = ImageSanitizer.SanitizeClipboardBitmap(retained, _config, preset);
                        if (res.Success && res.OutputBitmap != null)
                        {
                            if (!_config.DryRun)
                            {
                                if (_clipboardMonitor.SetClipboardImageClean(res.OutputBitmap))
                                {
                                    res.IsClipboardUpdated = true;
                                    _expiryController.UpdateActiveSummary("Image (Sanitized)");
                                }
                            }
                            _logger.Log(_config.DryRun ? "CLIPBOARD_IMAGE_SANITIZE [DRY_RUN]" : "CLIPBOARD_IMAGE_SANITIZED",
                                string.Format("Mode=Manual Preset={0} Signals={1}", preset, wm.Signals.Count));
                            if (_config.ShowDiffAfterClean)
                            {
                                ShowDiffWindow(res, true);
                                handedToDiff = true;
                            }
                        }
                    }
                    finally
                    {
                        if (res != null && !handedToDiff)
                        {
                            res.Dispose();
                        }
                        disposeRetained();
                    }
                },
                delegate(SanitizePreset preset)
                {
                    SanitizeResult res = null;
                    bool handedToDiff = false;
                    try
                    {
                        res = ImageSanitizer.SanitizeClipboardBitmap(retained, _config, preset);
                        if (res.Success)
                        {
                            ShowDiffWindow(res, true);
                            handedToDiff = true;
                        }
                    }
                    finally
                    {
                        if (res != null && !handedToDiff)
                        {
                            res.Dispose();
                        }
                        disposeRetained();
                    }
                },
                delegate
                {
                    _logger.Log("CLIPBOARD_IMAGE_KEPT_ORIGINAL", "Seq=" + seq);
                    disposeRetained();
                });

            _pasteWarning.FormClosed += delegate
            {
                disposeRetained();
            };
            _pasteWarning.Show();
        }

        private void ShowPasteWarningForFiles(
            string[] filePaths,
            string titleLine,
            Bitmap previewThumb,
            MetadataReport meta,
            WatermarkReport wm,
            uint seq)
        {
            ClosePasteWarning();

            _pasteWarning = new PasteWarningForm(
                titleLine,
                previewThumb,
                meta,
                wm,
                _config.DefaultDropPreset,
                delegate(SanitizePreset preset)
                {
                    List<SanitizeResult> results = new List<SanitizeResult>();
                    List<SanitizeResult> handedToDiff = new List<SanitizeResult>();
                    List<string> cleanedPaths = new List<string>();
                    string stagingDir = null;
                    bool keptStaging = false;
                    try
                    {
                        if (!_config.DryRun)
                        {
                            stagingDir = CreateClipboardStagingDir();
                            for (int i = 0; i < filePaths.Length; i++)
                            {
                                string p = filePaths[i];
                                if (!File.Exists(p))
                                {
                                    continue;
                                }
                                SanitizeResult res = ExecuteSanitizeFileForClipboard(p, _config, preset, stagingDir, i);
                                results.Add(res);
                                if (res.Success && !string.IsNullOrEmpty(res.OutputPath) && File.Exists(res.OutputPath))
                                {
                                    cleanedPaths.Add(res.OutputPath);
                                    if (res.WasAlreadyClean)
                                    {
                                        _logger.Log("FILE_ALREADY_CLEAN", string.Format("File={0} Preset={1} Output=Clipboard",
                                            AuditLogger.Quote(Path.GetFileName(p)),
                                            res.PresetUsed));
                                    }
                                }
                                else
                                {
                                    _logger.Log("CLIPBOARD_FILE_CLEAN_FAILED", string.Format("File={0} Error={1}",
                                        AuditLogger.Quote(p), AuditLogger.Quote(res.ErrorMessage)));
                                }
                            }

                            if (cleanedPaths.Count > 0)
                            {
                                ReleasePreviousClipboardStaging();
                                _activeClipboardStagingDir = stagingDir;
                                keptStaging = true;

                                if (_clipboardMonitor.CopyFilesToClipboard(cleanedPaths.ToArray()))
                                {
                                    for (int i = 0; i < results.Count; i++)
                                    {
                                        if (results[i].Success && !string.IsNullOrEmpty(results[i].OutputPath))
                                        {
                                            results[i].IsClipboardUpdated = true;
                                        }
                                    }
                                    string summary = cleanedPaths.Count == 1
                                        ? string.Format("File ({0}) [Sanitized]", Path.GetFileName(cleanedPaths[0]))
                                        : string.Format("Files ({0}) [Sanitized]", cleanedPaths.Count);
                                    _expiryController.UpdateActiveSummary(summary);
                                }
                                _logger.Log("CLIPBOARD_FILE_SANITIZED",
                                    string.Format("Mode=Manual Files={0} Preset={1} Tags={2} Signals={3}",
                                        cleanedPaths.Count, preset, meta.Entries.Count, wm.Signals.Count));
                            }
                            else if (results.Count > 0)
                            {
                                MessageBox.Show(GetDialogOwner(), results[0].ErrorMessage ?? "Failed to sanitize copied file(s).",
                                    "CleanDrop", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                        }
                        else
                        {
                            _logger.Log("CLIPBOARD_FILE_SANITIZE [DRY_RUN]",
                                string.Format("Mode=Manual Files={0} Preset={1} Tags={2} Signals={3}",
                                    filePaths.Length, preset, meta.Entries.Count, wm.Signals.Count));
                        }

                        if (_config.ShowDiffAfterClean && results.Count > 0)
                        {
                            int shown = 0;
                            for (int i = 0; i < results.Count && shown < 3; i++)
                            {
                                if (results[i].Success && !results[i].WasAlreadyClean)
                                {
                                    ShowDiffWindow(results[i], true, keptStaging ? stagingDir : null);
                                    handedToDiff.Add(results[i]);
                                    shown++;
                                }
                            }
                        }
                    }
                    finally
                    {
                        if (!keptStaging && !string.IsNullOrEmpty(stagingDir))
                        {
                            TryDeleteDirectoryQuiet(stagingDir);
                        }
                        for (int i = 0; i < results.Count; i++)
                        {
                            if (!handedToDiff.Contains(results[i]))
                            {
                                results[i].Dispose();
                            }
                        }
                    }
                },
                delegate(SanitizePreset preset)
                {
                    if (_config.DryRun)
                    {
                        SanitizeResult preview = new SanitizeResult();
                        preview.Success = true;
                        preview.SourcePath = filePaths[0];
                        preview.OutputPath = string.Empty;
                        preview.PresetUsed = preset;
                        preview.BeforeReport = meta;
                        preview.AfterReport = meta;
                        preview.WatermarkBefore = wm;
                        preview.AppliedTransforms.Add("[DRY-RUN] Preview only — no output file written.");
                        ShowDiffWindow(preview, true, null);
                        return;
                    }

                    string inspectDir = CreateClipboardStagingDir();
                    SanitizeResult res = ExecuteSanitizeFileForClipboard(filePaths[0], _config, preset, inspectDir, 0);
                    if (res.Success)
                    {
                        ShowDiffWindow(res, true, inspectDir);
                    }
                    else
                    {
                        string err = res.ErrorMessage;
                        res.Dispose();
                        TryDeleteDirectoryQuiet(inspectDir);
                        MessageBox.Show(GetDialogOwner(), err ?? "Failed to inspect/clean file.",
                            "CleanDrop", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                },
                delegate
                {
                    _logger.Log("CLIPBOARD_FILE_KEPT_ORIGINAL",
                        string.Format("Seq={0} Files={1}", seq, filePaths.Length));
                });

            _pasteWarning.Show();
        }

        private void ClosePasteWarning()
        {
            if (_pasteWarning != null)
            {
                PasteWarningForm pw = _pasteWarning;
                _pasteWarning = null;
                if (!pw.IsDisposed)
                {
                    pw.Close();
                    pw.Dispose();
                }
            }
        }

        private void CleanFileAndPresent(string filePath, SanitizePreset preset)
        {
            CleanFileAndPresent(filePath, preset, null, false);
        }

        private void CleanFileAndPresent(string filePath, SanitizePreset preset, bool? replaceInPlaceOverride, bool fromRightClick)
        {
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                return;
            }

            AppConfig runCfg = _config;
            if (replaceInPlaceOverride.HasValue)
            {
                runCfg = _config.Clone();
                runCfg.ReplaceInPlaceMetadata = replaceInPlaceOverride.Value;
                runCfg.ReplaceInPlaceStealth = replaceInPlaceOverride.Value;
            }
            else if (fromRightClick && preset == SanitizePreset.MetadataOnly)
            {
                runCfg = _config.Clone();
                runCfg.ReplaceInPlaceMetadata = _config.ContextMenuReplaceInPlace;
            }

            SanitizeResult res;
            if (PdfSanitizer.IsPdfExtension(filePath))
            {
                res = PdfSanitizer.SanitizeFile(filePath, runCfg);
            }
            else if (ImageSanitizer.IsSupportedImageExtension(filePath))
            {
                res = ImageSanitizer.SanitizeFile(filePath, runCfg, preset);
            }
            else
            {
                MessageBox.Show(GetDialogOwner(), "Unsupported file type: " + Path.GetExtension(filePath),
                    "CleanDrop", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (res.Success)
            {
                if (!string.IsNullOrEmpty(res.OutputPath))
                {
                    RecordRecentlyCleanedFile(res.OutputPath);
                }

                int before = res.BeforeReport != null ? res.BeforeReport.Entries.Count : 0;
                int after = res.AfterReport != null ? res.AfterReport.Entries.Count : 0;

                if (res.WasAlreadyClean)
                {
                    _logger.Log("FILE_ALREADY_CLEAN", string.Format("File={0} Preset={1} Reencoded={2} Output={3}",
                        AuditLogger.Quote(Path.GetFileName(filePath)),
                        res.PresetUsed,
                        runCfg.ForceReencodeMetadata,
                        AuditLogger.Quote(res.OutputPath)));
                    _dropZone.ShowCleanResult(res);

                    if (fromRightClick && (_dropZone == null || !_dropZone.Visible))
                    {
                        string msg = (res.ReplacedInPlace && runCfg.ForceReencodeMetadata)
                            ? "Re-encoded & replaced in-place (0 metadata tags): " + Path.GetFileName(filePath)
                            : "Already clean (0 metadata tags): " + Path.GetFileName(filePath);
                        _trayIcon.ShowBalloonTip(2000, "CleanDrop", msg, ToolTipIcon.Info);
                    }
                }
                else
                {
                    _logger.Log("FILE_CLEANED", string.Format("File={0} Preset={1} Tags={2}->{3} Output={4}",
                        AuditLogger.Quote(Path.GetFileName(filePath)),
                        res.PresetUsed, before, after,
                        AuditLogger.Quote(res.OutputPath)));

                    _dropZone.ShowCleanResult(res);
                    if (_config.ShowDiffAfterClean)
                    {
                        ShowDiffWindow(res, false);
                    }
                }
            }
            else
            {
                _logger.Log("FILE_CLEAN_FAILED", string.Format("File={0} Error={1}",
                    AuditLogger.Quote(filePath), AuditLogger.Quote(res.ErrorMessage)));
                string err = res.ErrorMessage;
                res.Dispose();
                MessageBox.Show(GetDialogOwner(), err ?? "Failed to clean file.",
                    "CleanDrop", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private IWin32Window GetDialogOwner()
        {
            if (_dropZone != null && !_dropZone.IsDisposed && _dropZone.Visible)
            {
                return _dropZone;
            }
            return null;
        }

        private void ShowDiffWindow(SanitizeResult result)
        {
            ShowDiffWindow(result, false, null);
        }

        private void ShowDiffWindow(SanitizeResult result, bool disposeResultOnClose)
        {
            ShowDiffWindow(result, disposeResultOnClose, null);
        }

        private void ShowDiffWindow(SanitizeResult result, bool disposeResultOnClose, string stagingDirToPin)
        {
            if (result == null) return;
            DiffForm diff = new DiffForm(result, _config, SetAlwaysShowDiff, CopyCleanedFileToClipboard);
            if (!string.IsNullOrEmpty(stagingDirToPin))
            {
                int pinCount;
                if (_pinnedStagingDirs.TryGetValue(stagingDirToPin, out pinCount))
                {
                    _pinnedStagingDirs[stagingDirToPin] = pinCount + 1;
                }
                else
                {
                    _pinnedStagingDirs[stagingDirToPin] = 1;
                }
            }
            if (_dropZone != null && !_dropZone.IsDisposed && _dropZone.TopMost)
            {
                diff.TopMost = true;
            }
            _openDiffForms.Add(diff);
            diff.FormClosed += delegate
            {
                _openDiffForms.Remove(diff);
                if (disposeResultOnClose)
                {
                    result.Dispose();
                }
                if (!string.IsNullOrEmpty(stagingDirToPin))
                {
                    int remaining;
                    if (_pinnedStagingDirs.TryGetValue(stagingDirToPin, out remaining))
                    {
                        remaining--;
                        if (remaining <= 0)
                        {
                            _pinnedStagingDirs.Remove(stagingDirToPin);
                            if (!string.Equals(_activeClipboardStagingDir, stagingDirToPin, StringComparison.OrdinalIgnoreCase))
                            {
                                TryDeleteDirectoryQuiet(stagingDirToPin);
                            }
                        }
                        else
                        {
                            _pinnedStagingDirs[stagingDirToPin] = remaining;
                        }
                    }
                }
            };
            diff.Show();
            diff.BringToFront();
            diff.Activate();
        }

        private void CopyCleanedFileToClipboard(string path)
        {
            if (IsInsideClipboardStaging(path))
            {
                PromoteStagingDirForPath(path);
            }
            else
            {
                RecordRecentlyCleanedFile(path);
            }
            if (_clipboardMonitor.CopyFileToClipboard(path))
            {
                _logger.Log("CLEAN_FILE_COPIED", "File=" + AuditLogger.Quote(Path.GetFileName(path)));
            }
        }

        private void OnClipboardExpired(string reason)
        {
            ClosePasteWarning();
            ReleasePreviousClipboardStaging();
        }

        private void RefreshStatusUi()
        {
            if (_exiting) return;

            ExpiryGuardState st = _expiryController.State;
            int rem = _expiryController.RemainingSeconds;
            Color badgeColor = UiTheme.Accent;
            string overlay = null;
            string statusLine;

            if (st == ExpiryGuardState.ArmedTimeout)
            {
                badgeColor = UiTheme.Warning;
                overlay = rem <= 99 ? rem.ToString() : "99";
                statusLine = string.Format("Expires in {0}s ({1})", rem, _expiryController.ActiveSummary);
            }
            else if (st == ExpiryGuardState.ArmedPaste)
            {
                badgeColor = UiTheme.Success;
                overlay = "P";
                statusLine = rem > 0
                    ? string.Format("Armed: Wipe on Paste (fallback {0}s)", rem)
                    : "Armed: Wipe on Paste";
            }
            else if (st == ExpiryGuardState.Paused)
            {
                badgeColor = UiTheme.Muted;
                overlay = "||";
                statusLine = string.Format("Paused ({0}m {1}s)", rem / 60, rem % 60);
            }
            else if (st == ExpiryGuardState.Pinned)
            {
                badgeColor = UiTheme.Accent;
                overlay = "*";
                statusLine = "Pinned (kept until next copy)";
            }
            else
            {
                badgeColor = _config.ExpiryMode == ClipboardExpiryMode.Disabled ? UiTheme.Muted : UiTheme.Accent;
                statusLine = _config.ExpiryMode == ClipboardExpiryMode.Disabled
                    ? "Clipboard Guard: Off"
                    : "Clipboard Guard: Idle";
            }

            if (_config.DryRun)
            {
                statusLine = "[DRY-RUN] " + statusLine;
            }

            string iconKey = badgeColor.ToArgb() + "|" + (overlay ?? string.Empty);
            if (iconKey != _lastIconKey)
            {
                _lastIconKey = iconKey;
                Icon nextIcon = UiTheme.CreateStatusIcon(badgeColor, overlay);
                Icon prev = _currentTrayIcon;
                _currentTrayIcon = nextIcon;
                _trayIcon.Icon = nextIcon;
                if (prev != null) prev.Dispose();
            }

            string tip = "CleanDrop — " + statusLine;
            if (tip.Length > 63) tip = tip.Substring(0, 63);
            _trayIcon.Text = tip;

            if (_mnuStatus != null)
            {
                _mnuStatus.Text = statusLine;
            }
            if (_dropZone != null && !_dropZone.IsDisposed)
            {
                _dropZone.UpdateClipboardStatus(statusLine, badgeColor);
            }
        }

        private void SyncMenuChecks()
        {
            _mnuModeTimeout.Checked = _config.ExpiryMode == ClipboardExpiryMode.TimeoutSeconds;
            _mnuModePaste.Checked = _config.ExpiryMode == ClipboardExpiryMode.ExpireAfterPaste;
            _mnuModeOff.Checked = _config.ExpiryMode == ClipboardExpiryMode.Disabled;

            _mnuImgWarn.Checked = _config.ImageGuardMode == ClipboardImageGuardMode.WarnAndAsk;
            _mnuImgAuto.Checked = _config.ImageGuardMode == ClipboardImageGuardMode.AutoSanitize;
            _mnuImgOff.Checked = _config.ImageGuardMode == ClipboardImageGuardMode.Off;

            _mnuDarkMode.Checked = _config.DarkMode;
            _mnuAlwaysDiff.Checked = _config.ShowDiffAfterClean;
            _mnuDryRun.Checked = _config.DryRun;
            _mnuContextMenu.Checked = ContextMenuManager.IsInstalled();
            _mnuStartup.Checked = StartupManager.IsEnabled();
        }

        private void SetDarkMode(bool dark)
        {
            _config.DarkMode = dark;
            UiTheme.SetDarkMode(dark);
            ApplyThemeToOpenForms();
            SaveAndApplyConfig();
            _logger.Log("THEME_CHANGED", "DarkMode=" + dark);
        }

        private void ApplyThemeToOpenForms()
        {
            if (_trayIcon != null && _trayIcon.ContextMenuStrip != null)
            {
                _trayIcon.ContextMenuStrip.Renderer = UiTheme.CreateMenuRenderer();
            }
            if (_dropZone != null && !_dropZone.IsDisposed)
            {
                _dropZone.ApplyTheme();
                _dropZone.SyncFromConfig();
            }
            if (_pasteWarning != null && !_pasteWarning.IsDisposed)
            {
                _pasteWarning.ApplyTheme();
            }
            for (int i = _openDiffForms.Count - 1; i >= 0; i--)
            {
                DiffForm d = _openDiffForms[i];
                if (d != null && !d.IsDisposed)
                {
                    d.ApplyTheme();
                }
                else
                {
                    _openDiffForms.RemoveAt(i);
                }
            }
            SyncMenuChecks();
        }

        private void SetExpiryMode(ClipboardExpiryMode mode)
        {
            _config.ExpiryMode = mode;
            SaveAndApplyConfig();
            _logger.Log("EXPIRY_MODE_CHANGED", "Mode=" + mode);
        }

        private void SetTimeoutSeconds(int seconds)
        {
            _config.ExpiryMode = ClipboardExpiryMode.TimeoutSeconds;
            _config.TimeoutSeconds = seconds;
            SaveAndApplyConfig();
            _logger.Log("TIMEOUT_CHANGED", "Seconds=" + seconds);
        }

        private void SetImageGuardMode(ClipboardImageGuardMode mode)
        {
            _config.ImageGuardMode = mode;
            SaveAndApplyConfig();
            _logger.Log("IMAGE_GUARD_CHANGED", "Mode=" + mode);
        }

        private void SetAlwaysShowDiff(bool show)
        {
            _config.ShowDiffAfterClean = show;
            SaveAndApplyConfig();
            if (_dropZone != null && !_dropZone.IsDisposed)
            {
                _dropZone.SyncFromConfig();
            }
        }

        private void OpenSettings()
        {
            using (SettingsForm dlg = new SettingsForm(_config, AppDomain.CurrentDomain.BaseDirectory, _logger.LogPath))
            {
                dlg.TopMost = true;
                if (dlg.ShowDialog(GetDialogOwner()) == DialogResult.OK)
                {
                    bool prevDark = _config.DarkMode;
                    _config = dlg.ResultConfig;
                    UiTheme.SetDarkMode(_config.DarkMode);
                    ApplyThemeToOpenForms();
                    SaveAndApplyConfig();
                    if (prevDark != _config.DarkMode)
                    {
                        _logger.Log("THEME_CHANGED", "DarkMode=" + _config.DarkMode);
                    }
                    _logger.Log("SETTINGS_SAVED", string.Format("Mode={0} Timeout={1}s ImageGuard={2} ShowDiff={3} DarkMode={4} ReplaceMeta={5} ReplaceStealth={6} ForceReencode={7} CtxInPlace={8}",
                        _config.ExpiryMode, _config.TimeoutSeconds, _config.ImageGuardMode, _config.ShowDiffAfterClean, _config.DarkMode,
                        _config.ReplaceInPlaceMetadata, _config.ReplaceInPlaceStealth, _config.ForceReencodeMetadata, _config.ContextMenuReplaceInPlace));
                }
            }
        }

        private void SaveAndApplyConfig()
        {
            _config.Validate();
            _configStore.Save(_config);
            _expiryController.UpdateConfig(_config);
            RefreshStatusUi();
        }

        private void StartIpcServer()
        {
            _ipcThread = new Thread(IpcListenLoop);
            _ipcThread.IsBackground = true;
            _ipcThread.Start();
        }

        private void IpcListenLoop()
        {
            while (!_exiting)
            {
                try
                {
                    using (NamedPipeServerStream server = new NamedPipeServerStream(
                        IpcPipeName, PipeDirection.In, 4, PipeTransmissionMode.Byte, PipeOptions.None))
                    {
                        server.WaitForConnection();
                        if (_exiting) break;

                        using (StreamReader reader = new StreamReader(server, Encoding.UTF8))
                        {
                            string line = reader.ReadLine();
                            if (!string.IsNullOrEmpty(line) && !_exiting)
                            {
                                _uiMarshal.BeginInvoke(new Action(delegate { HandleIpcCommand(line); }));
                            }
                        }
                    }
                }
                catch
                {
                    if (!_exiting) Thread.Sleep(200);
                }
            }
        }

        private void HandleIpcCommand(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return;
            int sep = raw.IndexOf('|');
            string cmd = sep >= 0 ? raw.Substring(0, sep) : raw;
            string arg = sep >= 0 ? raw.Substring(sep + 1) : string.Empty;

            if (cmd == "SHOW_DROPZONE")
            {
                _dropZone.ShowAndFocus();
            }
            else if (cmd == "CLEAN_META_REPLACE" && !string.IsNullOrEmpty(arg))
            {
                CleanFileAndPresent(arg, SanitizePreset.MetadataOnly, true, true);
            }
            else if (cmd == "CLEAN_META_SUBFOLDER" && !string.IsNullOrEmpty(arg))
            {
                CleanFileAndPresent(arg, SanitizePreset.MetadataOnly, false, true);
            }
            else if (cmd == "CLEAN_META" && !string.IsNullOrEmpty(arg))
            {
                CleanFileAndPresent(arg, SanitizePreset.MetadataOnly, null, true);
            }
            else if (cmd == "CLEAN_STEALTH_REPLACE" && !string.IsNullOrEmpty(arg))
            {
                CleanFileAndPresent(arg, SanitizePreset.Stealth, true, true);
            }
            else if (cmd == "CLEAN_STEALTH_SUBFOLDER" && !string.IsNullOrEmpty(arg))
            {
                CleanFileAndPresent(arg, SanitizePreset.Stealth, false, true);
            }
            else if (cmd == "CLEAN_STEALTH" && !string.IsNullOrEmpty(arg))
            {
                CleanFileAndPresent(arg, SanitizePreset.Stealth, null, true);
            }
            else if (cmd == "OPEN" && !string.IsNullOrEmpty(arg))
            {
                _dropZone.LoadFileForChoice(arg);
            }
        }

        private void ExitApplication()
        {
            _exiting = true;
            _logger.Log("EXITED", null);

            ClosePasteWarning();
            DiffForm[] openDiffs = _openDiffForms.ToArray();
            for (int i = 0; i < openDiffs.Length; i++)
            {
                if (openDiffs[i] != null && !openDiffs[i].IsDisposed)
                {
                    openDiffs[i].Close();
                    openDiffs[i].Dispose();
                }
            }
            _openDiffForms.Clear();

            if (_dropZone != null && !_dropZone.IsDisposed)
            {
                _dropZone.AllowRealClose();
                _dropZone.Close();
                _dropZone.Dispose();
            }
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            if (_currentTrayIcon != null)
            {
                _currentTrayIcon.Dispose();
                _currentTrayIcon = null;
            }
            _expiryController.Dispose();
            _pasteHook.Dispose();
            _clipboardMonitor.Dispose();
            _uiMarshal.Dispose();
            CleanupAllStagingDirs();

            // Unblock pipe server if waiting
            try
            {
                using (NamedPipeClientStream wake = new NamedPipeClientStream(".", IpcPipeName, PipeDirection.Out))
                {
                    wake.Connect(50);
                }
            }
            catch { }

            ExitThread();
        }
    }
}
