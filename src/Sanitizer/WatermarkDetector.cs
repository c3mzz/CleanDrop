using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using CleanDrop.Config;

namespace CleanDrop.Sanitizer
{
    public enum WatermarkRiskLevel
    {
        None = 0,
        Low = 1,
        Medium = 2,
        High = 3
    }

    public class WatermarkSignal
    {
        public string Source { get; set; }
        public string Confidence { get; set; }
        public string Detail { get; set; }

        public WatermarkSignal()
        {
        }

        public WatermarkSignal(string source, string confidence, string detail)
        {
            Source = source;
            Confidence = confidence;
            Detail = detail;
        }
    }

    public class WatermarkReport
    {
        public WatermarkRiskLevel RiskLevel { get; set; }
        public List<WatermarkSignal> Signals { get; set; }
        public string Summary { get; set; }

        public WatermarkReport()
        {
            RiskLevel = WatermarkRiskLevel.None;
            Signals = new List<WatermarkSignal>();
            Summary = "No watermark signals detected.";
        }
    }

    public static class WatermarkDetector
    {
        public static WatermarkReport Analyze(Bitmap bmp, MetadataReport meta, byte[] rawBytes, AppConfig cfg)
        {
            WatermarkReport report = new WatermarkReport();
            if (cfg == null)
            {
                cfg = new AppConfig();
            }

            if (cfg.DetectProvenanceMetadata)
            {
                CheckProvenanceSignals(meta, rawBytes, report);
            }

            if (bmp != null && bmp.Width >= 32 && bmp.Height >= 32)
            {
                if (cfg.DetectLsbAnomalies)
                {
                    CheckLsbSmoothPatchEntropy(bmp, report);
                }
                if (cfg.DetectTiledOverlay)
                {
                    CheckPeriodicTiledWatermark(bmp, report);
                }
                if (cfg.DetectCornerOverlay)
                {
                    CheckCornerOverlay(bmp, report);
                }
            }

            ComputeSummary(report);
            return report;
        }

        private static void CheckProvenanceSignals(MetadataReport meta, byte[] rawBytes, WatermarkReport report)
        {
            if (meta != null)
            {
                if (meta.HasAiOrProvenanceTag)
                {
                    report.Signals.Add(new WatermarkSignal(
                        "Provenance / AI Tag",
                        "High",
                        "Embedded C2PA/JUMBF or AI generator metadata detected."));
                }
                if (meta.HasGps)
                {
                    report.Signals.Add(new WatermarkSignal(
                        "GPS Location",
                        "High",
                        "Exact GPS coordinates present in EXIF metadata."));
                }
                if (meta.HasAuthorOrSoftware)
                {
                    report.Signals.Add(new WatermarkSignal(
                        "Author / Copyright",
                        "Medium",
                        "Artist, copyright, or authoring software metadata present."));
                }
            }

            if (rawBytes != null && rawBytes.Length > 0)
            {
                int scanLen = Math.Min(rawBytes.Length, 262144);
                string head = Encoding.GetEncoding(28591).GetString(rawBytes, 0, scanLen).ToLowerInvariant();
                if (!head.Contains("c2pa") && !head.Contains("jumb") && !head.Contains("synthid"))
                {
                    return;
                }
                if (meta == null || !meta.HasAiOrProvenanceTag)
                {
                    report.Signals.Add(new WatermarkSignal(
                        "Binary Provenance Marker",
                        "High",
                        "Raw file header contains C2PA/JUMBF/SynthID signature."));
                }
            }
        }

        private static void CheckLsbSmoothPatchEntropy(Bitmap bmp, WatermarkReport report)
        {
            int w = Math.Min(bmp.Width, 256);
            int h = Math.Min(bmp.Height, 256);
            int startX = (bmp.Width - w) / 2;
            int startY = (bmp.Height - h) / 2;

            Rectangle rect = new Rectangle(startX, startY, w, h);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride;
                byte[] buf = CopyBitmapDataRows(data, h, out stride);

                int smoothCount = 0;
                int ones = 0;
                int transitions = 0;
                int prevBit = -1;

                for (int y = 1; y < h - 1; y++)
                {
                    int row = y * stride;
                    int rowUp = (y - 1) * stride;
                    for (int x = 1; x < w - 1; x++)
                    {
                        int idx = row + x * 3;
                        int idxLeft = idx - 3;
                        int idxUp = rowUp + x * 3;

                        // Check upper 7 bits for smoothness in green channel
                        int g = buf[idx + 1] >> 1;
                        int gL = buf[idxLeft + 1] >> 1;
                        int gU = buf[idxUp + 1] >> 1;
                        if (Math.Abs(g - gL) <= 1 && Math.Abs(g - gU) <= 1 && buf[idx + 1] > 5 && buf[idx + 1] < 250)
                        {
                            int bit = buf[idx + 1] & 1;
                            smoothCount++;
                            ones += bit;
                            if (prevBit >= 0 && bit != prevBit)
                            {
                                transitions++;
                            }
                            prevBit = bit;
                        }
                        else
                        {
                            prevBit = -1;
                        }
                    }
                }

                if (smoothCount >= 500)
                {
                    double p1 = (double)ones / smoothCount;
                    double tr = (double)transitions / smoothCount;
                    // Natural smooth gradients rarely sit right at 50/50 random noise transitions
                    if (Math.Abs(p1 - 0.5) < 0.025 && tr > 0.45 && tr < 0.55)
                    {
                        report.Signals.Add(new WatermarkSignal(
                            "LSB Statistical Anomaly",
                            "Medium",
                            string.Format("Smooth regions ({0} px) show near-uniform random LSB entropy (p1={1:F2}).",
                                smoothCount, p1)));
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static void CheckPeriodicTiledWatermark(Bitmap bmp, WatermarkReport report)
        {
            const int S = 192;
            using (Bitmap small = new Bitmap(S, S, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                    g.DrawImage(bmp, 0, 0, S, S);
                }

                Rectangle rect = new Rectangle(0, 0, S, S);
                BitmapData data = small.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                double[,] lum = new double[S, S];
                try
                {
                    int stride;
                    byte[] buf = CopyBitmapDataRows(data, S, out stride);
                    for (int y = 0; y < S; y++)
                    {
                        int row = y * stride;
                        for (int x = 0; x < S; x++)
                        {
                            int idx = row + x * 3;
                            lum[y, x] = 0.114 * buf[idx] + 0.587 * buf[idx + 1] + 0.299 * buf[idx + 2];
                        }
                    }
                }
                finally
                {
                    small.UnlockBits(data);
                }

                // High-pass residual (subtract 5x5 local average)
                double[,] res = new double[S, S];
                for (int y = 2; y < S - 2; y++)
                {
                    for (int x = 2; x < S - 2; x++)
                    {
                        double sum = 0;
                        for (int dy = -2; dy <= 2; dy++)
                        {
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                sum += lum[y + dy, x + dx];
                            }
                        }
                        res[y, x] = lum[y, x] - (sum / 25.0);
                    }
                }

                double maxHorizCorr = 0.0;
                int bestLag = 0;
                for (int lag = 24; lag <= 96; lag += 2)
                {
                    double num = 0.0;
                    double denA = 0.0;
                    double denB = 0.0;
                    for (int y = 8; y < S - 8; y += 2)
                    {
                        for (int x = 8; x < S - 8 - lag; x += 2)
                        {
                            double a = res[y, x];
                            double b = res[y, x + lag];
                            num += a * b;
                            denA += a * a;
                            denB += b * b;
                        }
                    }
                    double denom = Math.Sqrt(denA * denB);
                    if (denom > 1e-6)
                    {
                        double corr = num / denom;
                        if (corr > maxHorizCorr)
                        {
                            maxHorizCorr = corr;
                            bestLag = lag;
                        }
                    }
                }

                if (maxHorizCorr > 0.36)
                {
                    report.Signals.Add(new WatermarkSignal(
                        "Periodic Tiled Pattern",
                        "Medium",
                        string.Format("Repeating high-frequency grid detected (corr={0:F2} at lag {1}).",
                            maxHorizCorr, bestLag)));
                }
            }
        }

        private static void CheckCornerOverlay(Bitmap bmp, WatermarkReport report)
        {
            if (bmp.Width < 120 || bmp.Height < 120)
            {
                return;
            }

            int boxW = Math.Max(24, (int)(bmp.Width * 0.18));
            int boxH = Math.Max(18, (int)(bmp.Height * 0.12));

            Rectangle brCorner = new Rectangle(bmp.Width - boxW, bmp.Height - boxH, boxW, boxH);
            Rectangle blCorner = new Rectangle(0, bmp.Height - boxH, boxW, boxH);
            Rectangle centerStrip = new Rectangle(bmp.Width / 2 - boxW / 2, bmp.Height - boxH * 2, boxW, boxH);

            double centerEdge = MeasureEdgeDensity(bmp, centerStrip);
            double brEdge = MeasureEdgeDensity(bmp, brCorner);
            double blEdge = MeasureEdgeDensity(bmp, blCorner);

            double baseline = Math.Max(centerEdge, 1.5);
            if (brEdge > baseline * 2.6 && brEdge > 7.5)
            {
                report.Signals.Add(new WatermarkSignal(
                    "Corner Overlay Candidate",
                    "Low",
                    string.Format("Bottom-right corner shows sharp isolated text/logo edge spike ({0:F1} vs {1:F1}).",
                        brEdge, centerEdge)));
            }
            else if (blEdge > baseline * 2.6 && blEdge > 7.5)
            {
                report.Signals.Add(new WatermarkSignal(
                    "Corner Overlay Candidate",
                    "Low",
                    string.Format("Bottom-left corner shows sharp isolated text/logo edge spike ({0:F1} vs {1:F1}).",
                        blEdge, centerEdge)));
            }
        }

        private static double MeasureEdgeDensity(Bitmap bmp, Rectangle rect)
        {
            rect.Intersect(new Rectangle(0, 0, bmp.Width, bmp.Height));
            if (rect.Width < 8 || rect.Height < 8)
            {
                return 0.0;
            }

            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
            try
            {
                int stride;
                byte[] buf = CopyBitmapDataRows(data, rect.Height, out stride);
                double sumGrad = 0.0;
                int count = 0;

                for (int y = 0; y < rect.Height - 1; y += 2)
                {
                    int row = y * stride;
                    int nextRow = (y + 1) * stride;
                    for (int x = 0; x < rect.Width - 1; x += 2)
                    {
                        int idx = row + x * 3;
                        int idxR = idx + 3;
                        int idxD = nextRow + x * 3;
                        int g = (buf[idx] + buf[idx + 1] + buf[idx + 2]) / 3;
                        int gR = (buf[idxR] + buf[idxR + 1] + buf[idxR + 2]) / 3;
                        int gD = (buf[idxD] + buf[idxD + 1] + buf[idxD + 2]) / 3;
                        sumGrad += Math.Abs(g - gR) + Math.Abs(g - gD);
                        count++;
                    }
                }
                return count == 0 ? 0.0 : sumGrad / count;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static byte[] CopyBitmapDataRows(BitmapData data, int height, out int absStride)
        {
            absStride = Math.Abs(data.Stride);
            byte[] buf = new byte[absStride * height];
            if (data.Stride >= 0)
            {
                Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            }
            else
            {
                long basePtr = data.Scan0.ToInt64();
                for (int y = 0; y < height; y++)
                {
                    IntPtr rowPtr = new IntPtr(basePtr + (long)y * data.Stride);
                    Marshal.Copy(rowPtr, buf, y * absStride, absStride);
                }
            }
            return buf;
        }

        private static void ComputeSummary(WatermarkReport report)
        {
            if (report.Signals.Count == 0)
            {
                report.RiskLevel = WatermarkRiskLevel.None;
                report.Summary = "No watermark or provenance signals detected.";
                return;
            }

            WatermarkRiskLevel maxRisk = WatermarkRiskLevel.Low;
            for (int i = 0; i < report.Signals.Count; i++)
            {
                string conf = report.Signals[i].Confidence;
                if (conf == "High")
                {
                    maxRisk = WatermarkRiskLevel.High;
                }
                else if (conf == "Medium" && maxRisk < WatermarkRiskLevel.Medium)
                {
                    maxRisk = WatermarkRiskLevel.Medium;
                }
            }
            report.RiskLevel = maxRisk;
            report.Summary = string.Format("{0} signal(s) detected (Risk: {1}).",
                report.Signals.Count, report.RiskLevel);
        }
    }
}
