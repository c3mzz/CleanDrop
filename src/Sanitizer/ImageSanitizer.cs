using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using CleanDrop.Config;

namespace CleanDrop.Sanitizer
{
    public class SanitizeResult : IDisposable
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public string SourcePath { get; set; }
        public string OutputPath { get; set; }
        public SanitizePreset PresetUsed { get; set; }
        public bool WasAlreadyClean { get; set; }
        public bool ReplacedInPlace { get; set; }
        public bool IsEphemeralClipboardCopy { get; set; }
        public bool IsClipboardUpdated { get; set; }
        public MetadataReport BeforeReport { get; set; }
        public MetadataReport AfterReport { get; set; }
        public WatermarkReport WatermarkBefore { get; set; }
        public List<string> AppliedTransforms { get; set; }
        public Bitmap OutputBitmap { get; set; }

        public SanitizeResult()
        {
            AppliedTransforms = new List<string>();
        }

        public void Dispose()
        {
            if (OutputBitmap != null)
            {
                OutputBitmap.Dispose();
                OutputBitmap = null;
            }
        }
    }

    public static class ImageSanitizer
    {
        public static bool IsSupportedImageExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".jpg" || ext == ".jpeg" || ext == ".png" ||
                   ext == ".bmp" || ext == ".gif" || ext == ".tif" || ext == ".tiff";
        }

        public static bool ShouldReplaceInPlace(AppConfig cfg, SanitizePreset preset)
        {
            if (cfg == null)
            {
                return preset != SanitizePreset.Stealth;
            }
            return preset == SanitizePreset.Stealth ? cfg.ReplaceInPlaceStealth : cfg.ReplaceInPlaceMetadata;
        }

        public static bool IsInsideOutputSubfolder(string path, string subfolderName)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string sub = string.IsNullOrEmpty(subfolderName) ? "cleaned" : subfolderName.Trim();
            if (string.IsNullOrEmpty(sub))
            {
                sub = "cleaned";
            }
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (string.IsNullOrEmpty(dir))
                {
                    return false;
                }
                string trimmedDir = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string parentName = Path.GetFileName(trimmedDir);
                if (string.IsNullOrEmpty(parentName))
                {
                    return false;
                }
                return string.Equals(parentName, sub, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        public static void AtomicReplaceFile(string tempPath, string targetPath)
        {
            if (string.IsNullOrEmpty(tempPath))
            {
                throw new ArgumentException("Temporary file path is required.", "tempPath");
            }
            if (string.IsNullOrEmpty(targetPath))
            {
                throw new ArgumentException("Target file path is required.", "targetPath");
            }
            if (!File.Exists(tempPath))
            {
                throw new FileNotFoundException("Temporary file not found.", tempPath);
            }

            if (!File.Exists(targetPath))
            {
                File.Move(tempPath, targetPath);
                return;
            }

            try
            {
                File.Replace(tempPath, targetPath, null, true);
                return;
            }
            catch (IOException)
            {
                FallbackReplaceFile(tempPath, targetPath);
            }
            catch (UnauthorizedAccessException)
            {
                FallbackReplaceFile(tempPath, targetPath);
            }
            catch (PlatformNotSupportedException)
            {
                FallbackReplaceFile(tempPath, targetPath);
            }
        }

        private static void FallbackReplaceFile(string tempPath, string targetPath)
        {
            if (!File.Exists(tempPath))
            {
                throw new FileNotFoundException("Temporary file not found during fallback replace.", tempPath);
            }
            File.Copy(tempPath, targetPath, true);
            try
            {
                File.Delete(tempPath);
            }
            catch
            {
            }
        }

        public static string ComputeOutputPath(string inputPath, string subfolderName)
        {
            string dir = Path.GetDirectoryName(inputPath);
            if (string.IsNullOrEmpty(dir))
            {
                dir = AppDomain.CurrentDomain.BaseDirectory;
            }
            string sub = string.IsNullOrEmpty(subfolderName) ? "cleaned" : subfolderName;
            string outDir = Path.Combine(dir, sub);
            Directory.CreateDirectory(outDir);
            return Path.Combine(outDir, Path.GetFileName(inputPath));
        }

        public static SanitizeResult SanitizeFile(string inputPath, AppConfig cfg, SanitizePreset preset)
        {
            return SanitizeFile(inputPath, cfg, preset, null);
        }

        public static SanitizeResult SanitizeFile(string inputPath, AppConfig cfg, SanitizePreset preset, string explicitOutputPath)
        {
            SanitizeResult res = new SanitizeResult();
            res.SourcePath = inputPath;
            res.PresetUsed = preset;

            if (cfg == null) cfg = new AppConfig();
            cfg.Validate();

            bool hasExplicitOutput = !string.IsNullOrEmpty(explicitOutputPath);
            bool replaceInPlace = hasExplicitOutput ? false : ShouldReplaceInPlace(cfg, preset);
            res.ReplacedInPlace = replaceInPlace;
            res.IsEphemeralClipboardCopy = hasExplicitOutput;

            try
            {
                if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath))
                {
                    res.ErrorMessage = "Input file does not exist.";
                    return res;
                }

                byte[] rawBytes = File.ReadAllBytes(inputPath);
                string ext = Path.GetExtension(inputPath).ToLowerInvariant();
                res.BeforeReport = MetadataInspector.InspectImageBytes(rawBytes, ext);
                res.BeforeReport.FilePath = inputPath;

                RotateFlipType orientTransform;
                Bitmap sourceBmp;
                using (MemoryStream ms = new MemoryStream(rawBytes))
                using (Image decoded = Image.FromStream(ms, false, false))
                {
                    orientTransform = GetExifOrientationTransform(decoded);
                    sourceBmp = CopyToCleanBitmap(decoded);
                }

                try
                {
                    bool needsOrientationBake = orientTransform != RotateFlipType.RotateNoneFlipNone;
                    if (needsOrientationBake)
                    {
                        sourceBmp.RotateFlip(orientTransform);
                    }

                    res.WatermarkBefore = WatermarkDetector.Analyze(sourceBmp, res.BeforeReport, rawBytes, cfg);

                    bool hasNoMetadata = res.BeforeReport != null && res.BeforeReport.Entries.Count == 0;

                    if (preset == SanitizePreset.MetadataOnly && hasNoMetadata && !needsOrientationBake)
                    {
                        res.WasAlreadyClean = true;
                        if (!cfg.ForceReencodeMetadata)
                        {
                            if (hasExplicitOutput)
                            {
                                string outDir = Path.GetDirectoryName(explicitOutputPath);
                                if (!string.IsNullOrEmpty(outDir))
                                {
                                    Directory.CreateDirectory(outDir);
                                }
                                if (!string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(explicitOutputPath), StringComparison.OrdinalIgnoreCase))
                                {
                                    File.Copy(inputPath, explicitOutputPath, true);
                                }
                                res.OutputPath = explicitOutputPath;
                                res.AfterReport = MetadataInspector.InspectFile(explicitOutputPath);
                                res.AppliedTransforms.Add("Already clean — 0 metadata tags found");
                                res.Success = true;
                                return res;
                            }
                            if (replaceInPlace)
                            {
                                res.OutputPath = inputPath;
                                res.AfterReport = res.BeforeReport;
                                res.AppliedTransforms.Add("Already clean — 0 metadata tags found; file left untouched");
                                res.Success = true;
                                return res;
                            }
                            else
                            {
                                string outPath = ComputeOutputPath(inputPath, cfg.OutputSubfolderName);
                                if (!string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(outPath), StringComparison.OrdinalIgnoreCase))
                                {
                                    File.Copy(inputPath, outPath, true);
                                }
                                res.OutputPath = outPath;
                                res.AfterReport = MetadataInspector.InspectFile(outPath);
                                res.AppliedTransforms.Add("Already clean — 0 metadata tags found");
                                res.Success = true;
                                return res;
                            }
                        }
                    }

                    if (!hasExplicitOutput &&
                        preset == SanitizePreset.Stealth &&
                        hasNoMetadata &&
                        (res.WatermarkBefore == null || res.WatermarkBefore.RiskLevel == WatermarkRiskLevel.None) &&
                        IsInsideOutputSubfolder(inputPath, cfg.OutputSubfolderName))
                    {
                        res.WasAlreadyClean = true;
                        res.OutputPath = inputPath;
                        res.AfterReport = res.BeforeReport;
                        res.AppliedTransforms.Add("Already cleaned in output subfolder — skipped");
                        res.Success = true;
                        return res;
                    }

                    if (needsOrientationBake)
                    {
                        res.AppliedTransforms.Add("Baked EXIF orientation into pixels");
                    }
                    if (res.WasAlreadyClean)
                    {
                        res.AppliedTransforms.Add("Re-encoded clean pixel buffer (0 metadata tags found; forced re-encode)");
                    }
                    else
                    {
                        res.AppliedTransforms.Add("Stripped all EXIF/XMP/PNG/ICC metadata chunks");
                    }

                    Bitmap processed = ApplyPipeline(sourceBmp, cfg, preset, res.AppliedTransforms);
                    try
                    {
                        if (hasExplicitOutput)
                        {
                            string outDir = Path.GetDirectoryName(explicitOutputPath);
                            if (!string.IsNullOrEmpty(outDir))
                            {
                                Directory.CreateDirectory(outDir);
                            }
                            res.OutputPath = explicitOutputPath;
                            SaveBitmapClean(processed, explicitOutputPath, ext, cfg.JpegQuality);
                            res.AfterReport = MetadataInspector.InspectFile(explicitOutputPath);
                            res.Success = true;
                        }
                        else if (replaceInPlace)
                        {
                            string dir = Path.GetDirectoryName(Path.GetFullPath(inputPath));
                            if (string.IsNullOrEmpty(dir))
                            {
                                dir = AppDomain.CurrentDomain.BaseDirectory;
                            }
                            string tempPath = Path.Combine(
                                dir,
                                Path.GetFileName(inputPath) + ".cleandrop." + Guid.NewGuid().ToString("N") + ".tmp");
                            try
                            {
                                SaveBitmapClean(processed, tempPath, ext, cfg.JpegQuality);
                                AtomicReplaceFile(tempPath, inputPath);
                            }
                            finally
                            {
                                if (File.Exists(tempPath))
                                {
                                    try
                                    {
                                        File.Delete(tempPath);
                                    }
                                    catch
                                    {
                                    }
                                }
                            }
                            res.OutputPath = inputPath;
                            res.AfterReport = MetadataInspector.InspectFile(inputPath);
                            res.Success = true;
                        }
                        else
                        {
                            string outPath = ComputeOutputPath(inputPath, cfg.OutputSubfolderName);
                            res.OutputPath = outPath;
                            SaveBitmapClean(processed, outPath, ext, cfg.JpegQuality);
                            res.AfterReport = MetadataInspector.InspectFile(outPath);
                            res.Success = true;
                        }
                    }
                    finally
                    {
                        if (processed != null && !object.ReferenceEquals(processed, sourceBmp))
                        {
                            processed.Dispose();
                        }
                    }
                }
                finally
                {
                    sourceBmp.Dispose();
                }
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.ErrorMessage = ex.Message;
            }

            return res;
        }

        public static SanitizeResult SanitizeClipboardBitmap(Bitmap inputBmp, AppConfig cfg, SanitizePreset preset)
        {
            SanitizeResult res = new SanitizeResult();
            res.SourcePath = "Clipboard Image";
            res.OutputPath = "Clipboard (Sanitized)";
            res.PresetUsed = preset;

            if (cfg == null) cfg = new AppConfig();
            cfg.Validate();

            try
            {
                if (inputBmp == null)
                {
                    res.ErrorMessage = "Clipboard image is empty.";
                    return res;
                }

                res.BeforeReport = MetadataInspector.InspectBitmap(inputBmp);
                res.WatermarkBefore = WatermarkDetector.Analyze(inputBmp, res.BeforeReport, null, cfg);

                using (Bitmap cleanBase = CopyToCleanBitmap(inputBmp))
                {
                    res.AppliedTransforms.Add("Re-encoded clean pixel buffer (metadata stripped)");
                    Bitmap processed = ApplyPipeline(cleanBase, cfg, preset, res.AppliedTransforms);
                    res.OutputBitmap = processed;
                    res.AfterReport = MetadataInspector.InspectBitmap(processed);
                    res.Success = true;
                }
            }
            catch (Exception ex)
            {
                res.Success = false;
                res.ErrorMessage = ex.Message;
            }

            return res;
        }

        private static RotateFlipType GetExifOrientationTransform(Image img)
        {
            try
            {
                PropertyItem[] props = img.PropertyItems;
                if (props != null)
                {
                    for (int i = 0; i < props.Length; i++)
                    {
                        if (props[i].Id == 0x0112 && props[i].Value != null && props[i].Value.Length >= 2)
                        {
                            ushort orient = BitConverter.ToUInt16(props[i].Value, 0);
                            return MapExifOrientation(orient);
                        }
                    }
                }
            }
            catch
            {
            }
            return RotateFlipType.RotateNoneFlipNone;
        }

        private static Bitmap CopyToCleanBitmap(Image img)
        {
            Bitmap clean = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
            clean.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(clean))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.DrawImage(img, 0, 0, img.Width, img.Height);
            }
            return clean;
        }

        private static Bitmap ApplyPipeline(Bitmap input, AppConfig cfg, SanitizePreset preset, List<string> log)
        {
            Bitmap current = CopyToCleanBitmap(input);
            try
            {
                if (preset == SanitizePreset.MetadataOnly)
                {
                    return current;
                }

                // 1. Border crop
                if (cfg.EnableBorderCrop && cfg.BorderCropPixels > 0)
                {
                    int crop = cfg.BorderCropPixels;
                    if (current.Width - crop * 2 >= 32 && current.Height - crop * 2 >= 32)
                    {
                        Bitmap cropped = CropBitmap(current, crop, crop, current.Width - crop * 2, current.Height - crop * 2);
                        current.Dispose();
                        current = cropped;
                        log.Add(string.Format("Border crop: {0} px per edge", crop));
                    }
                }

                // 2. Micro-rotation (< 1 degree) with automatic inscribed rectangle crop
                if (cfg.EnableMicroRotate && current.Width >= 64 && current.Height >= 64)
                {
                    double maxDeg = Math.Min(0.95, Math.Max(0.05, cfg.MicroRotateMaxDegrees));
                    double minDeg = Math.Min(0.15, maxDeg);
                    double mag = minDeg + NextRandomUnit() * (maxDeg - minDeg);
                    double angle = NextRandomBool() ? mag : -mag;

                    Bitmap rotated = RotateAndInscribedCrop(current, angle);
                    if (rotated != null)
                    {
                        current.Dispose();
                        current = rotated;
                        log.Add(string.Format("Micro-rotation: {0:+0.00;-0.00}° (auto-cropped corners)", angle));
                    }
                }

                // 3. Optional resize adjustment
                if (cfg.EnableResizeAdjust)
                {
                    int newW = current.Width;
                    int newH = current.Height;
                    if (cfg.ResizePercent > 0 && cfg.ResizePercent < 100)
                    {
                        newW = Math.Max(24, (int)Math.Round(newW * (cfg.ResizePercent / 100.0)));
                        newH = Math.Max(24, (int)Math.Round(newH * (cfg.ResizePercent / 100.0)));
                    }
                    if (cfg.MaxDimensionPx > 0 && (newW > cfg.MaxDimensionPx || newH > cfg.MaxDimensionPx))
                    {
                        double scale = (double)cfg.MaxDimensionPx / Math.Max(newW, newH);
                        newW = Math.Max(24, (int)Math.Round(newW * scale));
                        newH = Math.Max(24, (int)Math.Round(newH * scale));
                    }
                    if (newW != current.Width || newH != current.Height)
                    {
                        Bitmap resized = ResizeBitmap(current, newW, newH);
                        current.Dispose();
                        current = resized;
                        log.Add(string.Format("Resized to {0}x{1}", newW, newH));
                    }
                }

                // 4. Subtle noise + color/saturation/brightness micro-shift
                bool doNoise = cfg.EnableSubtleNoise && cfg.NoiseStrength > 0;
                bool doColor = cfg.EnableColorShift && (cfg.HueShiftMaxDegrees > 0 || cfg.SaturationShiftPercent > 0 || cfg.BrightnessShiftPercent > 0);
                if (doNoise || doColor)
                {
                    double hueShift = 0.0;
                    double satScale = 1.0;
                    double briScale = 1.0;
                    if (doColor)
                    {
                        hueShift = (NextRandomUnit() * 2.0 - 1.0) * cfg.HueShiftMaxDegrees;
                        satScale = 1.0 + ((NextRandomUnit() * 2.0 - 1.0) * (cfg.SaturationShiftPercent / 100.0));
                        briScale = 1.0 + ((NextRandomUnit() * 2.0 - 1.0) * (cfg.BrightnessShiftPercent / 100.0));
                    }

                    ApplyPixelPerturbations(current, doNoise ? cfg.NoiseStrength : 0, hueShift, satScale, briScale);

                    if (doNoise)
                    {
                        log.Add(string.Format("Added subtle pixel noise (±{0})", cfg.NoiseStrength));
                    }
                    if (doColor)
                    {
                        log.Add(string.Format("Color/sat micro-shift (hue {0:+0.0;-0.0}°, sat x{1:F3}, val x{2:F3})",
                            hueShift, satScale, briScale));
                    }
                }

                return current;
            }
            catch
            {
                if (current != null)
                {
                    current.Dispose();
                }
                throw;
            }
        }

        private static Bitmap CropBitmap(Bitmap src, int x, int y, int width, int height)
        {
            Bitmap dst = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            dst.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(src, new Rectangle(0, 0, width, height), new Rectangle(x, y, width, height), GraphicsUnit.Pixel);
            }
            return dst;
        }

        private static Bitmap RotateAndInscribedCrop(Bitmap src, double angleDeg)
        {
            double rad = Math.Abs(angleDeg) * Math.PI / 180.0;
            int marginX = (int)Math.Ceiling((src.Height * Math.Sin(rad)) / 2.0) + 2;
            int marginY = (int)Math.Ceiling((src.Width * Math.Sin(rad)) / 2.0) + 2;

            int outW = src.Width - marginX * 2;
            int outH = src.Height - marginY * 2;
            if (outW < 24 || outH < 24)
            {
                return null;
            }

            using (Bitmap rotated = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb))
            {
                rotated.SetResolution(96f, 96f);
                using (Graphics g = Graphics.FromImage(rotated))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.TranslateTransform(src.Width / 2f, src.Height / 2f);
                    g.RotateTransform((float)angleDeg);
                    g.TranslateTransform(-src.Width / 2f, -src.Height / 2f);
                    g.DrawImage(src, 0, 0, src.Width, src.Height);
                }
                return CropBitmap(rotated, marginX, marginY, outW, outH);
            }
        }

        private static Bitmap ResizeBitmap(Bitmap src, int newW, int newH)
        {
            Bitmap dst = new Bitmap(newW, newH, PixelFormat.Format32bppArgb);
            dst.SetResolution(96f, 96f);
            using (Graphics g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.DrawImage(src, 0, 0, newW, newH);
            }
            return dst;
        }

        private static void ApplyPixelPerturbations(Bitmap bmp, int noiseStrength, double hueShiftDeg, double satScale, double briScale)
        {
            Rectangle rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int byteCount = data.Stride * bmp.Height;
                byte[] buf = new byte[byteCount];
                Marshal.Copy(data.Scan0, buf, 0, byteCount);

                // Deterministic-per-pixel fast PRNG seeded from RNGCryptoServiceProvider
                byte[] seedBytes = new byte[8];
                using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
                {
                    rng.GetBytes(seedBytes);
                }
                uint state = BitConverter.ToUInt32(seedBytes, 0) ^ 0x9E3779B9u;
                if (state == 0) state = 0x12345678u;

                bool doColor = Math.Abs(hueShiftDeg) > 1e-4 || Math.Abs(satScale - 1.0) > 1e-4 || Math.Abs(briScale - 1.0) > 1e-4;
                int noiseSpan = noiseStrength * 2 + 1;

                for (int y = 0; y < bmp.Height; y++)
                {
                    int row = y * data.Stride;
                    for (int x = 0; x < bmp.Width; x++)
                    {
                        int idx = row + x * 4;
                        byte a = buf[idx + 3];
                        if (a == 0)
                        {
                            continue;
                        }

                        double r = buf[idx + 2];
                        double g = buf[idx + 1];
                        double b = buf[idx];

                        if (doColor)
                        {
                            AdjustHsl(ref r, ref g, ref b, hueShiftDeg, satScale, briScale);
                        }

                        if (noiseStrength > 0)
                        {
                            state ^= state << 13;
                            state ^= state >> 17;
                            state ^= state << 5;
                            int nR = (int)(state % (uint)noiseSpan) - noiseStrength;
                            state ^= state << 13;
                            state ^= state >> 17;
                            state ^= state << 5;
                            int nG = (int)(state % (uint)noiseSpan) - noiseStrength;
                            state ^= state << 13;
                            state ^= state >> 17;
                            state ^= state << 5;
                            int nB = (int)(state % (uint)noiseSpan) - noiseStrength;

                            r += nR;
                            g += nG;
                            b += nB;
                        }

                        buf[idx + 2] = ClampByte(r);
                        buf[idx + 1] = ClampByte(g);
                        buf[idx] = ClampByte(b);
                    }
                }

                Marshal.Copy(buf, 0, data.Scan0, byteCount);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static void AdjustHsl(ref double r, ref double g, ref double b, double hueDeg, double satScale, double briScale)
        {
            double rn = r / 255.0;
            double gn = g / 255.0;
            double bn = b / 255.0;

            double max = Math.Max(rn, Math.Max(gn, bn));
            double min = Math.Min(rn, Math.Min(gn, bn));
            double l = (max + min) * 0.5;
            double d = max - min;

            double h = 0.0;
            double s = 0.0;
            if (d > 1e-6)
            {
                s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
                if (max == rn) h = (gn - bn) / d + (gn < bn ? 6.0 : 0.0);
                else if (max == gn) h = (bn - rn) / d + 2.0;
                else h = (rn - gn) / d + 4.0;
                h /= 6.0;
            }

            h = (h + hueDeg / 360.0) % 1.0;
            if (h < 0.0) h += 1.0;
            s = Math.Max(0.0, Math.Min(1.0, s * satScale));
            l = Math.Max(0.0, Math.Min(1.0, l * briScale));

            if (s < 1e-6)
            {
                r = g = b = l * 255.0;
                return;
            }

            double q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
            double p = 2.0 * l - q;
            r = HueToRgb(p, q, h + 1.0 / 3.0) * 255.0;
            g = HueToRgb(p, q, h) * 255.0;
            b = HueToRgb(p, q, h - 1.0 / 3.0) * 255.0;
        }

        private static double HueToRgb(double p, double q, double t)
        {
            if (t < 0.0) t += 1.0;
            if (t > 1.0) t -= 1.0;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }

        private static void SaveBitmapClean(Bitmap bmp, string outPath, string ext, int jpegQuality)
        {
            if (ext == ".jpg" || ext == ".jpeg")
            {
                using (Bitmap rgb = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format24bppRgb))
                {
                    rgb.SetResolution(96f, 96f);
                    using (Graphics g = Graphics.FromImage(rgb))
                    {
                        g.Clear(Color.White);
                        g.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height);
                    }
                    ImageCodecInfo jpgCodec = GetEncoder(ImageFormat.Jpeg);
                    if (jpgCodec != null)
                    {
                        using (EncoderParameters ep = new EncoderParameters(1))
                        using (EncoderParameter qualityParam = new EncoderParameter(Encoder.Quality, (long)jpegQuality))
                        {
                            ep.Param[0] = qualityParam;
                            rgb.Save(outPath, jpgCodec, ep);
                            return;
                        }
                    }
                    rgb.Save(outPath, ImageFormat.Jpeg);
                }
                return;
            }

            if (ext == ".bmp")
            {
                bmp.Save(outPath, ImageFormat.Bmp);
                return;
            }
            if (ext == ".gif")
            {
                bmp.Save(outPath, ImageFormat.Gif);
                return;
            }
            if (ext == ".tif" || ext == ".tiff")
            {
                bmp.Save(outPath, ImageFormat.Tiff);
                return;
            }

            bmp.Save(outPath, ImageFormat.Png);
        }

        private static ImageCodecInfo GetEncoder(ImageFormat format)
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
            {
                if (codecs[i].FormatID == format.Guid)
                {
                    return codecs[i];
                }
            }
            return null;
        }

        private static RotateFlipType MapExifOrientation(ushort orientation)
        {
            switch (orientation)
            {
                case 2: return RotateFlipType.RotateNoneFlipX;
                case 3: return RotateFlipType.Rotate180FlipNone;
                case 4: return RotateFlipType.Rotate180FlipX;
                case 5: return RotateFlipType.Rotate90FlipX;
                case 6: return RotateFlipType.Rotate90FlipNone;
                case 7: return RotateFlipType.Rotate270FlipX;
                case 8: return RotateFlipType.Rotate270FlipNone;
                default: return RotateFlipType.RotateNoneFlipNone;
            }
        }

        private static byte ClampByte(double v)
        {
            if (v < 0.0) return 0;
            if (v > 255.0) return 255;
            return (byte)Math.Round(v);
        }

        private static double NextRandomUnit()
        {
            byte[] b = new byte[4];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(b);
            }
            uint val = BitConverter.ToUInt32(b, 0);
            return val / (double)uint.MaxValue;
        }

        private static bool NextRandomBool()
        {
            byte[] b = new byte[1];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(b);
            }
            return (b[0] & 1) == 1;
        }
    }
}
