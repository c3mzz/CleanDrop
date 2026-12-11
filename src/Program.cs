using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using CleanDrop.Config;
using CleanDrop.Sanitizer;
using CleanDrop.UI;

namespace CleanDrop
{
    public static class Program
    {
        private const string SingleInstanceMutexName = @"Local\CleanDrop_SingleInstance_Mutex";

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        public static int Main(string[] args)
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            AuditLogger logger = new AuditLogger();
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                logger.Log("CRASH_UNHANDLED", e.ExceptionObject != null ? e.ExceptionObject.ToString() : "Unknown");
            };
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                logger.Log("CRASH_THREAD", e.Exception != null ? e.Exception.ToString() : "Unknown");
            };

            string command = null;
            string targetPath = null;
            string outReportPath = null;
            bool noUi = false;
            bool? replaceInPlaceOverride = null;
            bool? forceReencodeOverride = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--inspect")
                {
                    command = "INSPECT";
                    if (i + 1 < args.Length && !string.IsNullOrEmpty(args[i + 1]) && !args[i + 1].StartsWith("--"))
                    {
                        targetPath = args[++i];
                    }
                }
                else if (a == "--clean-meta")
                {
                    command = "CLEAN_META";
                    if (i + 1 < args.Length && !string.IsNullOrEmpty(args[i + 1]) && !args[i + 1].StartsWith("--"))
                    {
                        targetPath = args[++i];
                    }
                }
                else if (a == "--clean-stealth")
                {
                    command = "CLEAN_STEALTH";
                    if (i + 1 < args.Length && !string.IsNullOrEmpty(args[i + 1]) && !args[i + 1].StartsWith("--"))
                    {
                        targetPath = args[++i];
                    }
                }
                else if (a == "--open")
                {
                    command = "OPEN";
                    if (i + 1 < args.Length && !string.IsNullOrEmpty(args[i + 1]) && !args[i + 1].StartsWith("--"))
                    {
                        targetPath = args[++i];
                    }
                }
                else if (a == "--out" && i + 1 < args.Length)
                {
                    outReportPath = args[++i];
                }
                else if (a == "--no-ui")
                {
                    noUi = true;
                }
                else if (a == "--replace-in-place")
                {
                    replaceInPlaceOverride = true;
                }
                else if (a == "--use-subfolder")
                {
                    replaceInPlaceOverride = false;
                }
                else if (a == "--no-force-reencode")
                {
                    forceReencodeOverride = false;
                }
                else if (!string.IsNullOrEmpty(a) && !a.StartsWith("--") && targetPath == null)
                {
                    targetPath = a;
                }
            }

            ConfigStore configStore = new ConfigStore();
            AppConfig cfg = configStore.Load();

            if (command == "INSPECT")
            {
                return RunHeadlessInspect(targetPath, outReportPath, cfg);
            }

            if ((command == "CLEAN_META" || command == "CLEAN_STEALTH") && noUi)
            {
                SanitizePreset preset = command == "CLEAN_STEALTH" ? SanitizePreset.Stealth : SanitizePreset.MetadataOnly;
                AppConfig runCfg = cfg;
                if (replaceInPlaceOverride.HasValue || forceReencodeOverride.HasValue)
                {
                    runCfg = cfg.Clone();
                    if (replaceInPlaceOverride.HasValue)
                    {
                        runCfg.ReplaceInPlaceMetadata = replaceInPlaceOverride.Value;
                        runCfg.ReplaceInPlaceStealth = replaceInPlaceOverride.Value;
                    }
                    if (forceReencodeOverride.HasValue)
                    {
                        runCfg.ForceReencodeMetadata = forceReencodeOverride.Value;
                    }
                }
                return RunHeadlessClean(targetPath, preset, outReportPath, runCfg, logger);
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, SingleInstanceMutexName, out createdNew))
            {
                if (!createdNew)
                {
                    string ipcCommand = command;
                    if (command == "CLEAN_META" && replaceInPlaceOverride.HasValue)
                    {
                        ipcCommand = replaceInPlaceOverride.Value ? "CLEAN_META_REPLACE" : "CLEAN_META_SUBFOLDER";
                    }
                    else if (command == "CLEAN_STEALTH" && replaceInPlaceOverride.HasValue)
                    {
                        ipcCommand = replaceInPlaceOverride.Value ? "CLEAN_STEALTH_REPLACE" : "CLEAN_STEALTH_SUBFOLDER";
                    }
                    string ipcPayload = string.IsNullOrEmpty(ipcCommand)
                        ? "SHOW_DROPZONE"
                        : ipcCommand + "|" + (targetPath ?? string.Empty);
                    TrySendIpc(ipcPayload);
                    return 0;
                }

                // If launched standalone with --clean-meta / --clean-stealth and not already running,
                // run one-shot clean + optional diff dialog, then exit cleanly.
                if (command == "CLEAN_META" || command == "CLEAN_STEALTH")
                {
                    SanitizePreset preset = command == "CLEAN_STEALTH" ? SanitizePreset.Stealth : SanitizePreset.MetadataOnly;
                    return RunOneShotUiClean(targetPath, preset, replaceInPlaceOverride, cfg, configStore, logger);
                }

                TrayApp app = new TrayApp(configStore, logger, command, targetPath);
                Application.Run(app);
                return 0;
            }
        }

        private static int RunHeadlessInspect(string path, string outReportPath, AppConfig cfg)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                WriteReport(outReportPath, "ERROR: File not found: " + (path ?? string.Empty));
                return 1;
            }

            MetadataReport meta = MetadataInspector.InspectFile(path);
            WatermarkReport wm = null;
            byte[] raw = File.ReadAllBytes(path);
            if (ImageSanitizer.IsSupportedImageExtension(path))
            {
                using (MemoryStream ms = new MemoryStream(raw))
                using (System.Drawing.Image img = System.Drawing.Image.FromStream(ms, false, false))
                using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(img))
                {
                    wm = WatermarkDetector.Analyze(bmp, meta, raw, cfg);
                }
            }
            else
            {
                wm = WatermarkDetector.Analyze(null, meta, raw, cfg);
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("FILE=" + path);
            sb.AppendLine("TYPE=" + meta.FileType);
            sb.AppendLine("SIZE=" + meta.FileSizeBytes);
            sb.AppendLine("DIMENSIONS=" + meta.Width + "x" + meta.Height);
            sb.AppendLine("METADATA_COUNT=" + meta.Entries.Count);
            sb.AppendLine("HAS_GPS=" + meta.HasGps);
            sb.AppendLine("HAS_CAMERA=" + meta.HasCameraInfo);
            sb.AppendLine("HAS_AUTHOR_SOFTWARE=" + meta.HasAuthorOrSoftware);
            sb.AppendLine("HAS_AI_PROVENANCE=" + meta.HasAiOrProvenanceTag);
            sb.AppendLine("ENCRYPTED_PDF=" + meta.IsEncryptedPdf);
            sb.AppendLine("WATERMARK_RISK=" + wm.RiskLevel);
            sb.AppendLine("WATERMARK_SUMMARY=" + wm.Summary);
            for (int i = 0; i < meta.Entries.Count; i++)
            {
                MetadataEntry e = meta.Entries[i];
                sb.AppendLine(string.Format("META[{0}]={1}|{2}|{3}", i, e.Category, e.Key, e.Value));
            }
            for (int i = 0; i < wm.Signals.Count; i++)
            {
                WatermarkSignal s = wm.Signals[i];
                sb.AppendLine(string.Format("SIGNAL[{0}]={1}|{2}|{3}", i, s.Source, s.Confidence, s.Detail));
            }

            WriteReport(outReportPath, sb.ToString());
            return 0;
        }

        private static int RunHeadlessClean(string path, SanitizePreset preset, string outReportPath, AppConfig cfg, AuditLogger logger)
        {
            SanitizeResult res = ExecuteSanitize(path, preset, cfg);
            try
            {
                if (!res.Success)
                {
                    logger.Log("FILE_CLEAN_FAILED", string.Format("File={0} Error={1}",
                        AuditLogger.Quote(path), AuditLogger.Quote(res.ErrorMessage)));
                    WriteReport(outReportPath, "ERROR=" + (res.ErrorMessage ?? "Unknown error"));
                    return 1;
                }

                int before = res.BeforeReport != null ? res.BeforeReport.Entries.Count : 0;
                int after = res.AfterReport != null ? res.AfterReport.Entries.Count : 0;
                if (res.WasAlreadyClean)
                {
                    logger.Log("FILE_ALREADY_CLEAN", string.Format("File={0} Preset={1} Output={2}",
                        AuditLogger.Quote(Path.GetFileName(path)),
                        res.PresetUsed,
                        AuditLogger.Quote(res.OutputPath)));
                }
                else
                {
                    logger.Log("FILE_CLEANED", string.Format("File={0} Preset={1} Tags={2}->{3} Output={4}",
                        AuditLogger.Quote(Path.GetFileName(path)),
                        res.PresetUsed, before, after,
                        AuditLogger.Quote(res.OutputPath)));
                }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("SUCCESS=True");
                sb.AppendLine("OUTPUT_PATH=" + res.OutputPath);
                sb.AppendLine("PRESET=" + res.PresetUsed);
                sb.AppendLine("BEFORE_COUNT=" + before);
                sb.AppendLine("AFTER_COUNT=" + after);
                sb.AppendLine("AFTER_WIDTH=" + (res.AfterReport != null ? res.AfterReport.Width : 0));
                sb.AppendLine("AFTER_HEIGHT=" + (res.AfterReport != null ? res.AfterReport.Height : 0));
                sb.AppendLine("WAS_ALREADY_CLEAN=" + res.WasAlreadyClean);
                sb.AppendLine("REPLACED_IN_PLACE=" + res.ReplacedInPlace);
                WriteReport(outReportPath, sb.ToString());
                return 0;
            }
            finally
            {
                res.Dispose();
            }
        }

        private static int RunOneShotUiClean(string path, SanitizePreset preset, bool? replaceInPlaceOverride, AppConfig cfg, ConfigStore store, AuditLogger logger)
        {
            UiTheme.SetDarkMode(cfg.DarkMode);
            AppConfig runCfg = cfg;
            if (replaceInPlaceOverride.HasValue)
            {
                runCfg = cfg.Clone();
                runCfg.ReplaceInPlaceMetadata = replaceInPlaceOverride.Value;
                runCfg.ReplaceInPlaceStealth = replaceInPlaceOverride.Value;
            }
            else if (preset == SanitizePreset.MetadataOnly)
            {
                runCfg = cfg.Clone();
                runCfg.ReplaceInPlaceMetadata = cfg.ContextMenuReplaceInPlace;
            }

            using (SanitizeResult res = ExecuteSanitize(path, preset, runCfg))
            {
                if (!res.Success)
                {
                    MessageBox.Show(res.ErrorMessage ?? "Failed to clean file.", "CleanDrop",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }

                int before = res.BeforeReport != null ? res.BeforeReport.Entries.Count : 0;
                int after = res.AfterReport != null ? res.AfterReport.Entries.Count : 0;
                if (res.WasAlreadyClean)
                {
                    logger.Log("FILE_ALREADY_CLEAN", string.Format("File={0} Preset={1} Output={2}",
                        AuditLogger.Quote(Path.GetFileName(path)),
                        res.PresetUsed,
                        AuditLogger.Quote(res.OutputPath)));
                    return 0;
                }

                logger.Log("FILE_CLEANED", string.Format("File={0} Preset={1} Tags={2}->{3} Output={4}",
                    AuditLogger.Quote(Path.GetFileName(path)),
                    res.PresetUsed, before, after,
                    AuditLogger.Quote(res.OutputPath)));

                if (cfg.ShowDiffAfterClean)
                {
                    using (DiffForm diff = new DiffForm(
                        res,
                        cfg,
                        delegate(bool show)
                        {
                            cfg.ShowDiffAfterClean = show;
                            store.Save(cfg);
                        },
                        delegate(string fileToCopy)
                        {
                            try
                            {
                                System.Collections.Specialized.StringCollection sc = new System.Collections.Specialized.StringCollection();
                                sc.Add(fileToCopy);
                                Clipboard.SetFileDropList(sc);
                            }
                            catch { }
                        }))
                    {
                        Application.Run(diff);
                    }
                }
                return 0;
            }
        }

        private static SanitizeResult ExecuteSanitize(string path, SanitizePreset preset, AppConfig cfg)
        {
            if (PdfSanitizer.IsPdfExtension(path))
            {
                return PdfSanitizer.SanitizeFile(path, cfg);
            }
            return ImageSanitizer.SanitizeFile(path, cfg, preset);
        }

        private static void WriteReport(string outPath, string content)
        {
            if (!string.IsNullOrEmpty(outPath))
            {
                string dir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                File.WriteAllText(outPath, content, Encoding.UTF8);
            }
            else
            {
                Console.WriteLine(content);
            }
        }

        private static bool TrySendIpc(string payload)
        {
            try
            {
                using (NamedPipeClientStream client = new NamedPipeClientStream(".", TrayApp.IpcPipeName, PipeDirection.Out))
                {
                    client.Connect(1500);
                    using (StreamWriter writer = new StreamWriter(client, Encoding.UTF8))
                    {
                        writer.WriteLine(payload);
                        writer.Flush();
                    }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }
    }
}
