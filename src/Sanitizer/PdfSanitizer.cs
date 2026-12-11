using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using CleanDrop.Config;

namespace CleanDrop.Sanitizer
{
    public static class PdfSanitizer
    {
        private static readonly string[] InfoKeys = new string[]
        {
            "Title", "Author", "Subject", "Keywords", "Creator",
            "Producer", "CreationDate", "ModDate", "Trapped"
        };

        public static bool IsPdfExtension(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            return string.Equals(Path.GetExtension(path), ".pdf", StringComparison.OrdinalIgnoreCase);
        }

        public static SanitizeResult SanitizeFile(string inputPath, AppConfig cfg)
        {
            return SanitizeFile(inputPath, cfg, null);
        }

        public static SanitizeResult SanitizeFile(string inputPath, AppConfig cfg, string explicitOutputPath)
        {
            SanitizeResult res = new SanitizeResult();
            res.SourcePath = inputPath;
            res.PresetUsed = SanitizePreset.MetadataOnly;

            if (cfg == null) cfg = new AppConfig();
            cfg.Validate();

            bool hasExplicitOutput = !string.IsNullOrEmpty(explicitOutputPath);
            bool replaceInPlace = hasExplicitOutput ? false : ImageSanitizer.ShouldReplaceInPlace(cfg, SanitizePreset.MetadataOnly);
            res.ReplacedInPlace = replaceInPlace;
            res.IsEphemeralClipboardCopy = hasExplicitOutput;

            try
            {
                if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath))
                {
                    res.ErrorMessage = "Input PDF does not exist.";
                    return res;
                }

                byte[] bytes = File.ReadAllBytes(inputPath);
                res.BeforeReport = MetadataInspector.InspectFile(inputPath);
                res.WatermarkBefore = WatermarkDetector.Analyze(null, res.BeforeReport, bytes, cfg);

                if (res.BeforeReport.IsEncryptedPdf)
                {
                    res.Success = false;
                    res.ErrorMessage = "Encrypted PDF detected — skipped to avoid corruption.";
                    return res;
                }

                byte[] scrubbed = (byte[])bytes.Clone();
                int infoScrubbed = ScrubPdfInfoEntries(scrubbed);
                int xmpScrubbed = ScrubUncompressedXmp(scrubbed);
                int refScrubbed = ScrubMetadataReferences(scrubbed);

                bool alreadyClean = res.BeforeReport != null &&
                                    res.BeforeReport.Entries.Count == 0 &&
                                    infoScrubbed == 0 &&
                                    xmpScrubbed == 0 &&
                                    refScrubbed == 0;

                if (alreadyClean)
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
                            string cleanOutPath = ImageSanitizer.ComputeOutputPath(inputPath, cfg.OutputSubfolderName);
                            if (!string.Equals(Path.GetFullPath(inputPath), Path.GetFullPath(cleanOutPath), StringComparison.OrdinalIgnoreCase))
                            {
                                File.Copy(inputPath, cleanOutPath, true);
                            }
                            res.OutputPath = cleanOutPath;
                            res.AfterReport = MetadataInspector.InspectFile(cleanOutPath);
                            res.AppliedTransforms.Add("Already clean — 0 metadata tags found");
                            res.Success = true;
                            return res;
                        }
                    }
                }

                if (infoScrubbed > 0)
                {
                    res.AppliedTransforms.Add(string.Format("Scrubbed {0} PDF /Info metadata field(s) in-place (xref offsets preserved)", infoScrubbed));
                }
                if (xmpScrubbed > 0)
                {
                    res.AppliedTransforms.Add(string.Format("Wiped {0} embedded XMP packet(s) in-place", xmpScrubbed));
                }
                if (refScrubbed > 0)
                {
                    res.AppliedTransforms.Add(string.Format("Removed {0} catalog /Metadata reference(s)", refScrubbed));
                }
                if (infoScrubbed == 0 && xmpScrubbed == 0 && refScrubbed == 0)
                {
                    if (replaceInPlace)
                    {
                        if (!cfg.ForceReencodeMetadata)
                        {
                            res.AppliedTransforms.Add("No removable PDF metadata tags found; file left unchanged");
                            res.OutputPath = inputPath;
                            res.AfterReport = res.BeforeReport;
                            res.Success = true;
                            return res;
                        }
                        res.AppliedTransforms.Add("Refreshed clean PDF in-place (0 metadata tags found; forced re-write)");
                    }
                    else
                    {
                        res.AppliedTransforms.Add("No removable PDF metadata tags found; copied clean copy");
                    }
                }

                if (hasExplicitOutput)
                {
                    string outDir = Path.GetDirectoryName(explicitOutputPath);
                    if (!string.IsNullOrEmpty(outDir))
                    {
                        Directory.CreateDirectory(outDir);
                    }
                    res.OutputPath = explicitOutputPath;
                    File.WriteAllBytes(explicitOutputPath, scrubbed);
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
                        File.WriteAllBytes(tempPath, scrubbed);
                        ImageSanitizer.AtomicReplaceFile(tempPath, inputPath);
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
                    string outPath = ImageSanitizer.ComputeOutputPath(inputPath, cfg.OutputSubfolderName);
                    res.OutputPath = outPath;
                    File.WriteAllBytes(outPath, scrubbed);
                    res.AfterReport = MetadataInspector.InspectFile(outPath);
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

        private static int ScrubPdfInfoEntries(byte[] buf)
        {
            string latin = Encoding.GetEncoding(28591).GetString(buf);
            List<int[]> infoRanges = FindPdfInfoObjectRanges(latin);

            if (infoRanges.Count > 0)
            {
                int total = 0;
                for (int r = 0; r < infoRanges.Count; r++)
                {
                    total += ScrubPdfInfoRange(buf, latin, infoRanges[r][0], infoRanges[r][1]);
                }
                return total;
            }

            return ScrubPdfInfoRange(buf, latin, 0, buf.Length);
        }

        private static List<int[]> FindPdfInfoObjectRanges(string latin)
        {
            List<int[]> ranges = new List<int[]>();
            HashSet<string> seenRefs = new HashSet<string>();

            MatchCollection infoRefs = Regex.Matches(latin, @"/Info\s+(\d+)\s+(\d+)\s+R\b");
            for (int i = 0; i < infoRefs.Count; i++)
            {
                string objNum = infoRefs[i].Groups[1].Value;
                string genNum = infoRefs[i].Groups[2].Value;
                string refKey = objNum + " " + genNum;
                if (!seenRefs.Add(refKey))
                {
                    continue;
                }

                string objPattern = @"(?<![0-9])" + objNum + @"\s+" + genNum + @"\s+obj\b";
                MatchCollection objMatches = Regex.Matches(latin, objPattern);
                for (int m = 0; m < objMatches.Count; m++)
                {
                    int bodyStart = objMatches[m].Index + objMatches[m].Length;
                    int bodyEnd = FindPdfEndObj(latin, bodyStart);
                    if (bodyEnd > bodyStart)
                    {
                        ranges.Add(new int[] { bodyStart, bodyEnd });
                    }
                }
            }

            return ranges;
        }

        private static int FindPdfEndObj(string latin, int start)
        {
            int pos = start;
            int len = latin.Length;
            while (pos < len)
            {
                char c = latin[pos];
                if (c == '(')
                {
                    int end = FindLiteralStringEnd(latin, pos, len);
                    if (end > pos)
                    {
                        pos = end + 1;
                        continue;
                    }
                }
                else if (c == 'e' && pos + 6 <= len &&
                         latin[pos + 1] == 'n' && latin[pos + 2] == 'd' &&
                         latin[pos + 3] == 'o' && latin[pos + 4] == 'b' &&
                         latin[pos + 5] == 'j')
                {
                    bool prevOk = (pos == start) || !char.IsLetterOrDigit(latin[pos - 1]);
                    bool nextOk = (pos + 6 == len) || !char.IsLetterOrDigit(latin[pos + 6]);
                    if (prevOk && nextOk)
                    {
                        return pos;
                    }
                }
                pos++;
            }
            return -1;
        }

        private static int ScrubPdfInfoRange(byte[] buf, string latin, int rangeStart, int rangeEnd)
        {
            int count = 0;

            for (int k = 0; k < InfoKeys.Length; k++)
            {
                string key = "/" + InfoKeys[k];
                int searchPos = rangeStart;
                while (searchPos < rangeEnd)
                {
                    int idx = latin.IndexOf(key, searchPos, rangeEnd - searchPos, StringComparison.Ordinal);
                    if (idx < 0) break;

                    int afterKey = idx + key.Length;
                    // Ensure exact key boundary (whitespace, '(', '<', or '/')
                    if (afterKey < rangeEnd)
                    {
                        char nextCh = latin[afterKey];
                        if (char.IsLetterOrDigit(nextCh))
                        {
                            searchPos = afterKey;
                            continue;
                        }
                    }

                    int p = afterKey;
                    while (p < rangeEnd && (buf[p] == 0x20 || buf[p] == 0x09 || buf[p] == 0x0D || buf[p] == 0x0A))
                    {
                        p++;
                    }

                    if (p < rangeEnd && buf[p] == (byte)'(')
                    {
                        int end = FindLiteralStringEnd(buf, p, rangeEnd);
                        if (end > p + 1)
                        {
                            // Replace (...) with () + spaces of exact same byte length
                            buf[p] = (byte)'(';
                            buf[p + 1] = (byte)')';
                            for (int i = p + 2; i <= end; i++)
                            {
                                buf[i] = 0x20;
                            }
                            count++;
                            searchPos = end + 1;
                            continue;
                        }
                        if (end > p)
                        {
                            searchPos = end + 1;
                            continue;
                        }
                    }
                    else if (p < rangeEnd && buf[p] == (byte)'<')
                    {
                        // Avoid matching dictionary start '<<'
                        if (p + 1 < rangeEnd && buf[p + 1] != (byte)'<')
                        {
                            int end = FindHexStringEnd(buf, p, rangeEnd);
                            if (end > p + 1)
                            {
                                buf[p] = (byte)'<';
                                buf[p + 1] = (byte)'>';
                                for (int i = p + 2; i <= end; i++)
                                {
                                    buf[i] = 0x20;
                                }
                                count++;
                                searchPos = end + 1;
                                continue;
                            }
                            if (end > p)
                            {
                                searchPos = end + 1;
                                continue;
                            }
                        }
                    }

                    searchPos = afterKey;
                }
            }

            return count;
        }

        private static int FindLiteralStringEnd(byte[] buf, int start, int limit)
        {
            int depth = 0;
            for (int i = start; i < limit; i++)
            {
                byte b = buf[i];
                if (b == (byte)'\\')
                {
                    i++; // skip escaped byte
                    continue;
                }
                if (b == (byte)'(')
                {
                    depth++;
                }
                else if (b == (byte)')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        private static int FindLiteralStringEnd(string s, int start, int limit)
        {
            int depth = 0;
            for (int i = start; i < limit; i++)
            {
                char c = s[i];
                if (c == '\\')
                {
                    i++; // skip escaped char
                    continue;
                }
                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        private static int FindHexStringEnd(byte[] buf, int start, int limit)
        {
            for (int i = start + 1; i < limit; i++)
            {
                byte b = buf[i];
                if (b == (byte)'>')
                {
                    return i;
                }
                if (!((b >= (byte)'0' && b <= (byte)'9') ||
                      (b >= (byte)'a' && b <= (byte)'f') ||
                      (b >= (byte)'A' && b <= (byte)'F') ||
                      b == 0x20 || b == 0x09 || b == 0x0D || b == 0x0A))
                {
                    return -1;
                }
            }
            return -1;
        }

        private static int ScrubUncompressedXmp(byte[] buf)
        {
            string latin = Encoding.GetEncoding(28591).GetString(buf);
            MatchCollection matches = Regex.Matches(latin, @"<x:xmpmeta[\s\S]*?</x:xmpmeta>");
            for (int i = 0; i < matches.Count; i++)
            {
                Match m = matches[i];
                for (int p = m.Index; p < m.Index + m.Length; p++)
                {
                    buf[p] = 0x20;
                }
            }
            return matches.Count;
        }

        private static int ScrubMetadataReferences(byte[] buf)
        {
            string latin = Encoding.GetEncoding(28591).GetString(buf);
            MatchCollection matches = Regex.Matches(latin, @"/Metadata\s+\d+\s+\d+\s+R");
            for (int i = 0; i < matches.Count; i++)
            {
                Match m = matches[i];
                for (int p = m.Index; p < m.Index + m.Length; p++)
                {
                    buf[p] = 0x20;
                }
            }
            return matches.Count;
        }
    }
}
