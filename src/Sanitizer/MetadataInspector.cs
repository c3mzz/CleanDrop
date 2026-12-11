using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace CleanDrop.Sanitizer
{
    public class MetadataEntry
    {
        public string Category { get; set; }
        public string Key { get; set; }
        public string Value { get; set; }
        public bool IsSensitive { get; set; }

        public MetadataEntry()
        {
        }

        public MetadataEntry(string category, string key, string value, bool isSensitive)
        {
            Category = category;
            Key = key;
            Value = value;
            IsSensitive = isSensitive;
        }
    }

    public class MetadataReport
    {
        public string FilePath { get; set; }
        public string FileType { get; set; }
        public long FileSizeBytes { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public List<MetadataEntry> Entries { get; set; }
        public bool HasGps { get; set; }
        public bool HasCameraInfo { get; set; }
        public bool HasAuthorOrSoftware { get; set; }
        public bool HasAiOrProvenanceTag { get; set; }
        public bool IsEncryptedPdf { get; set; }

        public MetadataReport()
        {
            Entries = new List<MetadataEntry>();
            FileType = "Unknown";
        }
    }

    public static class MetadataInspector
    {
        private static readonly Dictionary<int, string> ExifTagNames = BuildExifTagMap();

        private static readonly string[] PdfInfoKeys = new string[]
        {
            "Title", "Author", "Subject", "Keywords", "Creator",
            "Producer", "CreationDate", "ModDate", "Trapped"
        };

        private static readonly string[] AiProvenanceKeywords = new string[]
        {
            "parameters", "prompt", "workflow", "negative prompt",
            "stable diffusion", "comfyui", "midjourney", "dall-e",
            "firefly", "synthid", "c2pa", "trainedalgorithmicmedia",
            "automatic1111", "novelai", "invokeai", "digitalguid"
        };

        public static MetadataReport InspectFile(string path)
        {
            MetadataReport report = new MetadataReport();
            report.FilePath = path;

            if (string.IsNullOrEmpty(path))
            {
                return report;
            }

            try
            {
                if (!File.Exists(path))
                {
                    return report;
                }

                byte[] bytes = File.ReadAllBytes(path);
                report.FileSizeBytes = bytes.Length;
                string ext = Path.GetExtension(path);
                if (ext == null) ext = string.Empty;
                ext = ext.ToLowerInvariant();

                if (ext == ".pdf" || IsPdfHeader(bytes))
                {
                    report.FileType = "PDF";
                    InspectPdfBytes(bytes, report);
                    return report;
                }

                InspectImageBytesInternal(bytes, ext, report);
                return report;
            }
            catch
            {
                return report;
            }
        }

        public static MetadataReport InspectImageBytes(byte[] bytes, string extensionHint)
        {
            MetadataReport report = new MetadataReport();
            if (bytes == null)
            {
                return report;
            }
            report.FileSizeBytes = bytes.Length;
            InspectImageBytesInternal(bytes, extensionHint == null ? string.Empty : extensionHint.ToLowerInvariant(), report);
            return report;
        }

        public static MetadataReport InspectBitmap(Bitmap bmp)
        {
            MetadataReport report = new MetadataReport();
            report.FileType = "Clipboard Bitmap";
            if (bmp == null)
            {
                return report;
            }
            report.Width = bmp.Width;
            report.Height = bmp.Height;
            ReadGdiPropertyItems(bmp, report);
            return report;
        }

        private static void InspectImageBytesInternal(byte[] bytes, string ext, MetadataReport report)
        {
            if (IsPng(bytes))
            {
                report.FileType = "PNG";
                ParsePngChunks(bytes, report);
            }
            else if (IsJpeg(bytes))
            {
                report.FileType = "JPEG";
                ParseJpegSegments(bytes, report);
            }
            else if (ext == ".gif")
            {
                report.FileType = "GIF";
            }
            else if (ext == ".bmp")
            {
                report.FileType = "BMP";
            }
            else if (ext == ".tif" || ext == ".tiff")
            {
                report.FileType = "TIFF";
            }
            else
            {
                report.FileType = string.IsNullOrEmpty(ext) ? "Image" : ext.TrimStart('.').ToUpperInvariant();
            }

            try
            {
                using (MemoryStream ms = new MemoryStream(bytes))
                using (Image img = Image.FromStream(ms, false, false))
                {
                    report.Width = img.Width;
                    report.Height = img.Height;
                    ReadGdiPropertyItems(img, report);
                }
            }
            catch
            {
                // Keep header-parsed metadata even if GDI+ cannot decode
            }
        }

        private static void ReadGdiPropertyItems(Image img, MetadataReport report)
        {
            PropertyItem[] items;
            try
            {
                items = img.PropertyItems;
            }
            catch
            {
                return;
            }

            if (items == null || items.Length == 0)
            {
                return;
            }

            for (int i = 0; i < items.Length; i++)
            {
                PropertyItem item = items[i];
                if (IsGdiInternalEncodingTag(item.Id))
                {
                    continue;
                }
                string tagName;
                if (!ExifTagNames.TryGetValue(item.Id, out tagName))
                {
                    tagName = string.Format("EXIF_0x{0:X4}", item.Id);
                }

                string value = DecodePropertyItemValue(item);
                if (string.IsNullOrEmpty(value))
                {
                    value = string.Format("({0} bytes, type {1})", item.Len, item.Type);
                }

                bool isGps = item.Id >= 0x0000 && item.Id <= 0x001F;
                bool isCamera = item.Id == 0x010F || item.Id == 0x0110 || item.Id == 0xA430 ||
                                item.Id == 0xA431 || item.Id == 0xA432 || item.Id == 0xA433 || item.Id == 0xA434;
                bool isAuthorSoft = item.Id == 0x0131 || item.Id == 0x013B || item.Id == 0x8298 ||
                                    item.Id == 0x9C9B || item.Id == 0x9C9C || item.Id == 0x9C9D ||
                                    item.Id == 0x9C9E || item.Id == 0x9C9F;

                if (isGps) report.HasGps = true;
                if (isCamera) report.HasCameraInfo = true;
                if (isAuthorSoft) report.HasAuthorOrSoftware = true;
                CheckAiProvenance(tagName, value, report);

                string cat = isGps ? "EXIF GPS" : "EXIF";
                AddUniqueEntry(report, cat, tagName, Truncate(value, 180), isGps || isCamera || isAuthorSoft);
            }
        }

        private static void ParseJpegSegments(byte[] bytes, MetadataReport report)
        {
            int pos = 2;
            while (pos + 4 <= bytes.Length)
            {
                if (bytes[pos] != 0xFF)
                {
                    break;
                }
                while (pos < bytes.Length && bytes[pos] == 0xFF)
                {
                    pos++;
                }
                if (pos >= bytes.Length)
                {
                    break;
                }

                byte marker = bytes[pos++];
                if (marker == 0xD9 || marker == 0xDA) // EOI or SOS
                {
                    break;
                }
                if (marker == 0x00 || (marker >= 0xD0 && marker <= 0xD8))
                {
                    continue;
                }
                if (pos + 2 > bytes.Length)
                {
                    break;
                }

                int segLen = (bytes[pos] << 8) | bytes[pos + 1];
                pos += 2;
                int dataLen = segLen - 2;
                if (dataLen < 0 || pos + dataLen > bytes.Length)
                {
                    break;
                }

                if (marker == 0xE1) // APP1 (EXIF or XMP)
                {
                    string head = Encoding.ASCII.GetString(bytes, pos, Math.Min(dataLen, 32));
                    if (head.StartsWith("http://ns.adobe.com/xap/1.0/"))
                    {
                        string xmp = Encoding.UTF8.GetString(bytes, pos, dataLen);
                        CheckAiProvenance("XMP", xmp, report);
                        report.HasAuthorOrSoftware = true;
                        AddUniqueEntry(report, "JPEG XMP", "APP1 XMP Packet",
                            string.Format("{0} bytes", dataLen), true);
                        ExtractXmpFields(xmp, report);
                    }
                    else if (head.StartsWith("Exif"))
                    {
                        AddUniqueEntry(report, "JPEG Segment", "APP1 EXIF Header",
                            string.Format("{0} bytes", dataLen), true);
                    }
                }
                else if (marker == 0xED) // APP13 IPTC
                {
                    report.HasAuthorOrSoftware = true;
                    AddUniqueEntry(report, "JPEG IPTC", "APP13 IPTC Block",
                        string.Format("{0} bytes", dataLen), true);
                }
                else if (marker == 0xE2) // APP2 ICC / MPF
                {
                    string head2 = Encoding.ASCII.GetString(bytes, pos, Math.Min(dataLen, 16));
                    if (head2.IndexOf("ICC_PROFILE", StringComparison.Ordinal) >= 0)
                    {
                        AddUniqueEntry(report, "JPEG ICC", "ICC Color Profile",
                            string.Format("{0} bytes", dataLen), false);
                    }
                }
                else if (marker == 0xEB) // APP11 JUMBF / C2PA
                {
                    string raw = Encoding.ASCII.GetString(bytes, pos, Math.Min(dataLen, 64)).ToLowerInvariant();
                    if (raw.Contains("jumb") || raw.Contains("c2pa"))
                    {
                        report.HasAiOrProvenanceTag = true;
                        AddUniqueEntry(report, "Provenance", "APP11 JUMBF/C2PA",
                            string.Format("{0} bytes", dataLen), true);
                    }
                }
                else if (marker == 0xFE) // COM
                {
                    string comment = Encoding.UTF8.GetString(bytes, pos, dataLen).Trim('\0', ' ');
                    report.HasAuthorOrSoftware = true;
                    CheckAiProvenance("JPEG Comment", comment, report);
                    AddUniqueEntry(report, "JPEG Comment", "COM", Truncate(comment, 160), true);
                }

                pos += dataLen;
            }
        }

        private static void ParsePngChunks(byte[] bytes, MetadataReport report)
        {
            int pos = 8; // skip 8-byte PNG signature
            while (pos + 12 <= bytes.Length)
            {
                uint len = ReadUInt32BE(bytes, pos);
                string chunkType = Encoding.ASCII.GetString(bytes, pos + 4, 4);
                int dataPos = pos + 8;
                if (len > (uint)(bytes.Length - dataPos - 4))
                {
                    break;
                }

                int dataLen = (int)len;
                if (chunkType == "tEXt")
                {
                    ParsePngTextChunk(bytes, dataPos, dataLen, false, false, report);
                }
                else if (chunkType == "zTXt")
                {
                    ParsePngTextChunk(bytes, dataPos, dataLen, true, false, report);
                }
                else if (chunkType == "iTXt")
                {
                    ParsePngTextChunk(bytes, dataPos, dataLen, false, true, report);
                }
                else if (chunkType == "eXIf")
                {
                    report.HasCameraInfo = true;
                    AddUniqueEntry(report, "PNG eXIf", "Embedded EXIF Chunk",
                        string.Format("{0} bytes", dataLen), true);
                }
                else if (chunkType == "tIME")
                {
                    if (dataLen == 7)
                    {
                        int yr = (bytes[dataPos] << 8) | bytes[dataPos + 1];
                        string ts = string.Format("{0:D4}-{1:D2}-{2:D2} {3:D2}:{4:D2}:{5:D2}",
                            yr, bytes[dataPos + 2], bytes[dataPos + 3],
                            bytes[dataPos + 4], bytes[dataPos + 5], bytes[dataPos + 6]);
                        AddUniqueEntry(report, "PNG tIME", "Last Modified", ts, true);
                    }
                }
                else if (chunkType == "iCCP")
                {
                    AddUniqueEntry(report, "PNG iCCP", "ICC Color Profile",
                        string.Format("{0} bytes", dataLen), false);
                }
                else if (chunkType == "caBX" || chunkType == "jumb")
                {
                    report.HasAiOrProvenanceTag = true;
                    AddUniqueEntry(report, "Provenance", "PNG " + chunkType + " (C2PA/JUMBF)",
                        string.Format("{0} bytes", dataLen), true);
                }

                pos = dataPos + dataLen + 4; // skip CRC
                if (chunkType == "IEND")
                {
                    break;
                }
            }
        }

        private static void ParsePngTextChunk(byte[] bytes, int offset, int len, bool compressed, bool isInternational, MetadataReport report)
        {
            int nulIdx = Array.IndexOf(bytes, (byte)0, offset, len);
            if (nulIdx < 0)
            {
                return;
            }

            string keyword = Encoding.GetEncoding(28591).GetString(bytes, offset, nulIdx - offset);
            string textValue = string.Empty;

            if (!isInternational)
            {
                if (!compressed)
                {
                    int valStart = nulIdx + 1;
                    int valLen = (offset + len) - valStart;
                    if (valLen > 0)
                    {
                        textValue = Encoding.UTF8.GetString(bytes, valStart, valLen);
                    }
                }
                else
                {
                    // zTXt: keyword \0 compression_method(1 byte) compressed_text
                    int compStart = nulIdx + 2;
                    int compLen = (offset + len) - compStart;
                    if (compLen > 2)
                    {
                        textValue = DecompressZlib(bytes, compStart, compLen);
                    }
                }
            }
            else
            {
                // iTXt: keyword \0 compFlag(1) compMethod(1) langTag \0 transKeyword \0 text
                int p = nulIdx + 1;
                if (p + 2 <= offset + len)
                {
                    byte compFlag = bytes[p];
                    p += 2; // skip compFlag + compMethod
                    int langEnd = Array.IndexOf(bytes, (byte)0, p, (offset + len) - p);
                    if (langEnd >= 0)
                    {
                        p = langEnd + 1;
                        int transEnd = Array.IndexOf(bytes, (byte)0, p, (offset + len) - p);
                        if (transEnd >= 0)
                        {
                            p = transEnd + 1;
                            int rem = (offset + len) - p;
                            if (rem > 0)
                            {
                                textValue = compFlag == 1
                                    ? DecompressZlib(bytes, p, rem)
                                    : Encoding.UTF8.GetString(bytes, p, rem);
                            }
                        }
                    }
                }
            }

            if (keyword.IndexOf("Software", StringComparison.OrdinalIgnoreCase) >= 0 ||
                keyword.IndexOf("Author", StringComparison.OrdinalIgnoreCase) >= 0 ||
                keyword.IndexOf("Creator", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                report.HasAuthorOrSoftware = true;
            }

            CheckAiProvenance(keyword, textValue, report);
            if (keyword.IndexOf("xmp", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                ExtractXmpFields(textValue, report);
            }

            string cat = isInternational ? "PNG iTXt" : (compressed ? "PNG zTXt" : "PNG tEXt");
            AddUniqueEntry(report, cat, keyword, Truncate(textValue, 180), true);
        }

        private static void InspectPdfBytes(byte[] bytes, MetadataReport report)
        {
            string latin = Latin1Decode(bytes);

            if (Regex.IsMatch(latin, @"/Encrypt\b"))
            {
                report.IsEncryptedPdf = true;
                AddUniqueEntry(report, "PDF Security", "/Encrypt", "Encrypted PDF detected", true);
            }

            List<int[]> infoRanges = FindPdfInfoObjectRanges(latin);
            if (infoRanges.Count > 0)
            {
                for (int r = 0; r < infoRanges.Count; r++)
                {
                    InspectPdfInfoRange(latin, infoRanges[r][0], infoRanges[r][1], report);
                }
            }
            else
            {
                InspectPdfInfoRange(latin, 0, latin.Length, report);
            }

            // Scan uncompressed XMP blocks
            MatchCollection xmpMatches = Regex.Matches(latin, @"<x:xmpmeta[\s\S]*?</x:xmpmeta>");
            for (int i = 0; i < xmpMatches.Count; i++)
            {
                string xmp = xmpMatches[i].Value;
                report.HasAuthorOrSoftware = true;
                CheckAiProvenance("PDF XMP", xmp, report);
                AddUniqueEntry(report, "PDF XMP", "x:xmpmeta Packet",
                    string.Format("{0} bytes", xmp.Length), true);
                ExtractXmpFields(xmp, report);
            }

            // Detect /Metadata reference even if compressed
            Match metaRef = Regex.Match(latin, @"/Metadata\s+\d+\s+\d+\s+R");
            if (metaRef.Success)
            {
                AddUniqueEntry(report, "PDF Catalog", "/Metadata Ref", metaRef.Value, true);
            }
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
                    int end = FindPdfLiteralStringEnd(latin, pos, len);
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

        private static void InspectPdfInfoRange(string latin, int rangeStart, int rangeEnd, MetadataReport report)
        {
            for (int i = 0; i < PdfInfoKeys.Length; i++)
            {
                string key = PdfInfoKeys[i];
                string marker = "/" + key;
                int searchPos = rangeStart;
                while (searchPos < rangeEnd)
                {
                    int idx = latin.IndexOf(marker, searchPos, rangeEnd - searchPos, StringComparison.Ordinal);
                    if (idx < 0)
                    {
                        break;
                    }

                    int afterKey = idx + marker.Length;
                    if (afterKey < rangeEnd && char.IsLetterOrDigit(latin[afterKey]))
                    {
                        searchPos = afterKey;
                        continue;
                    }

                    int p = afterKey;
                    while (p < rangeEnd && (latin[p] == ' ' || latin[p] == '\t' || latin[p] == '\r' || latin[p] == '\n'))
                    {
                        p++;
                    }

                    string rawToken = null;
                    if (p < rangeEnd && latin[p] == '(')
                    {
                        int end = FindPdfLiteralStringEnd(latin, p, rangeEnd);
                        if (end > p)
                        {
                            rawToken = latin.Substring(p, end - p + 1);
                            searchPos = end + 1;
                        }
                        else
                        {
                            searchPos = afterKey;
                            continue;
                        }
                    }
                    else if (p < rangeEnd && latin[p] == '<' && p + 1 < rangeEnd && latin[p + 1] != '<')
                    {
                        int end = FindPdfHexStringEnd(latin, p, rangeEnd);
                        if (end > p)
                        {
                            rawToken = latin.Substring(p, end - p + 1);
                            searchPos = end + 1;
                        }
                        else
                        {
                            searchPos = afterKey;
                            continue;
                        }
                    }
                    else
                    {
                        searchPos = afterKey;
                        continue;
                    }

                    string decoded = DecodePdfStringToken(rawToken);
                    if (!string.IsNullOrEmpty(decoded))
                    {
                        if (key == "Author" || key == "Creator" || key == "Producer")
                        {
                            report.HasAuthorOrSoftware = true;
                        }
                        CheckAiProvenance(key, decoded, report);
                        AddUniqueEntry(report, "PDF /Info", "/" + key, Truncate(decoded, 180), true);
                    }
                }
            }
        }

        private static int FindPdfLiteralStringEnd(string s, int start, int limit)
        {
            int depth = 0;
            for (int i = start; i < limit; i++)
            {
                char c = s[i];
                if (c == '\\')
                {
                    i++; // skip escaped character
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

        private static int FindPdfHexStringEnd(string s, int start, int limit)
        {
            for (int i = start + 1; i < limit; i++)
            {
                char c = s[i];
                if (c == '>')
                {
                    return i;
                }
                if (!((c >= '0' && c <= '9') ||
                      (c >= 'a' && c <= 'f') ||
                      (c >= 'A' && c <= 'F') ||
                      c == ' ' || c == '\t' || c == '\r' || c == '\n'))
                {
                    return -1;
                }
            }
            return -1;
        }

        private static void ExtractXmpFields(string xmp, MetadataReport report)
        {
            if (string.IsNullOrEmpty(xmp))
            {
                return;
            }
            string[] tags = new string[]
            {
                "dc:creator", "dc:title", "dc:description", "xmp:CreatorTool",
                "pdf:Producer", "photoshop:AuthorsPosition", "Iptc4xmpExt:DigitalSourceType"
            };
            for (int i = 0; i < tags.Length; i++)
            {
                string tag = tags[i];
                Match m = Regex.Match(xmp, @"<" + Regex.Escape(tag) + @"[^>]*>([\s\S]*?)</" + Regex.Escape(tag) + @">");
                if (m.Success)
                {
                    string inner = Regex.Replace(m.Groups[1].Value, @"<[^>]+>", " ").Trim();
                    inner = Regex.Replace(inner, @"\s+", " ");
                    if (!string.IsNullOrEmpty(inner))
                    {
                        report.HasAuthorOrSoftware = true;
                        CheckAiProvenance(tag, inner, report);
                        AddUniqueEntry(report, "XMP Field", tag, Truncate(inner, 160), true);
                    }
                }
            }
        }

        private static void CheckAiProvenance(string key, string val, MetadataReport report)
        {
            string combined = ((key ?? string.Empty) + " " + (val ?? string.Empty)).ToLowerInvariant();
            for (int i = 0; i < AiProvenanceKeywords.Length; i++)
            {
                if (combined.Contains(AiProvenanceKeywords[i]))
                {
                    report.HasAiOrProvenanceTag = true;
                    return;
                }
            }
        }

        private static void AddUniqueEntry(MetadataReport report, string category, string key, string value, bool sensitive)
        {
            for (int i = 0; i < report.Entries.Count; i++)
            {
                MetadataEntry existing = report.Entries[i];
                if (existing.Category == category && existing.Key == key && existing.Value == value)
                {
                    return;
                }
            }
            report.Entries.Add(new MetadataEntry(category, key, value, sensitive));
        }

        private static bool IsGdiInternalEncodingTag(int id)
        {
            // GDI+ synthesizes PropertyItems for JPEG DQT tables and PNG gAMA/sRGB/pHYs chunks
            return id == 0x5090 || id == 0x5091 ||
                   id == 0x0301 || id == 0x0303 ||
                   id == 0x5110 || id == 0x5111 || id == 0x5112;
        }

        private static string DecodePropertyItemValue(PropertyItem item)
        {
            if (item.Value == null || item.Value.Length == 0)
            {
                return string.Empty;
            }

            // XP* Windows UTF-16LE tags
            if (item.Id >= 0x9C9B && item.Id <= 0x9C9F)
            {
                return Encoding.Unicode.GetString(item.Value).TrimEnd('\0', ' ');
            }

            // UserComment (0x9286)
            if (item.Id == 0x9286 && item.Value.Length > 8)
            {
                string prefix = Encoding.ASCII.GetString(item.Value, 0, 8);
                if (prefix.StartsWith("UNICODE"))
                {
                    return Encoding.Unicode.GetString(item.Value, 8, item.Value.Length - 8).TrimEnd('\0', ' ');
                }
                return Encoding.ASCII.GetString(item.Value, 8, item.Value.Length - 8).TrimEnd('\0', ' ');
            }

            // ASCII string
            if (item.Type == 2)
            {
                return Encoding.UTF8.GetString(item.Value).TrimEnd('\0', ' ');
            }

            // Rational (type 5 = unsigned, type 10 = signed)
            if ((item.Type == 5 || item.Type == 10) && item.Value.Length >= 8)
            {
                int count = item.Value.Length / 8;
                if ((item.Id == 0x0002 || item.Id == 0x0004) && count == 3)
                {
                    double d = ReadRational(item.Value, 0, item.Type == 10);
                    double m = ReadRational(item.Value, 8, item.Type == 10);
                    double s = ReadRational(item.Value, 16, item.Type == 10);
                    return string.Format("{0:F0}° {1:F0}' {2:F2}\"", d, m, s);
                }

                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < Math.Min(count, 4); i++)
                {
                    if (i > 0) sb.Append(", ");
                    double v = ReadRational(item.Value, i * 8, item.Type == 10);
                    sb.Append(v.ToString("0.####"));
                }
                return sb.ToString();
            }

            // Short (type 3)
            if (item.Type == 3 && item.Value.Length >= 2)
            {
                return BitConverter.ToUInt16(item.Value, 0).ToString();
            }

            // Long (type 4)
            if (item.Type == 4 && item.Value.Length >= 4)
            {
                return BitConverter.ToUInt32(item.Value, 0).ToString();
            }

            // Byte / Undefined printable ASCII check
            if (item.Type == 1 || item.Type == 7)
            {
                if (item.Value.Length <= 4)
                {
                    return BitConverter.ToString(item.Value);
                }
            }

            return string.Empty;
        }

        private static double ReadRational(byte[] buf, int offset, bool signed)
        {
            if (signed)
            {
                int num = BitConverter.ToInt32(buf, offset);
                int den = BitConverter.ToInt32(buf, offset + 4);
                return den == 0 ? 0.0 : (double)num / den;
            }
            else
            {
                uint num = BitConverter.ToUInt32(buf, offset);
                uint den = BitConverter.ToUInt32(buf, offset + 4);
                return den == 0 ? 0.0 : (double)num / den;
            }
        }

        private static string DecodePdfStringToken(string token)
        {
            if (string.IsNullOrEmpty(token))
            {
                return string.Empty;
            }
            if (token.StartsWith("(") && token.EndsWith(")") && token.Length >= 2)
            {
                string inner = token.Substring(1, token.Length - 2);
                inner = inner.Replace(@"\(", "(").Replace(@"\)", ")").Replace(@"\\", @"\");
                return inner.Trim();
            }
            if (token.StartsWith("<") && token.EndsWith(">") && token.Length >= 2)
            {
                string hex = Regex.Replace(token.Substring(1, token.Length - 2), @"\s+", string.Empty);
                if (hex.Length < 2)
                {
                    return string.Empty;
                }
                if (hex.Length % 2 == 1) hex += "0";
                byte[] raw = new byte[hex.Length / 2];
                for (int i = 0; i < raw.Length; i++)
                {
                    raw[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
                }
                if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
                {
                    return Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2).Trim('\0', ' ');
                }
                return Latin1Decode(raw).Trim('\0', ' ');
            }
            return string.Empty;
        }

        private static string DecompressZlib(byte[] data, int offset, int length)
        {
            try
            {
                if (length <= 2)
                {
                    return string.Empty;
                }
                // Skip 2-byte zlib header
                using (MemoryStream input = new MemoryStream(data, offset + 2, length - 2))
                using (DeflateStream ds = new DeflateStream(input, CompressionMode.Decompress))
                using (MemoryStream output = new MemoryStream())
                {
                    byte[] buf = new byte[4096];
                    int read;
                    while ((read = ds.Read(buf, 0, buf.Length)) > 0)
                    {
                        output.Write(buf, 0, read);
                        if (output.Length > 262144) break;
                    }
                    return Encoding.UTF8.GetString(output.ToArray());
                }
            }
            catch
            {
                return "(compressed text)";
            }
        }

        private static bool IsPdfHeader(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 5) return false;
            return bytes[0] == 0x25 && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x46 && bytes[4] == 0x2D;
        }

        private static bool IsPng(byte[] bytes)
        {
            return bytes != null && bytes.Length >= 8 &&
                   bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
        }

        private static bool IsJpeg(byte[] bytes)
        {
            return bytes != null && bytes.Length >= 3 &&
                   bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        }

        private static uint ReadUInt32BE(byte[] b, int offset)
        {
            return ((uint)b[offset] << 24) | ((uint)b[offset + 1] << 16) | ((uint)b[offset + 2] << 8) | b[offset + 3];
        }

        private static string Latin1Decode(byte[] bytes)
        {
            return Encoding.GetEncoding(28591).GetString(bytes);
        }

        private static string Truncate(string s, int maxLen)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            if (s.Length <= maxLen) return s;
            return s.Substring(0, maxLen) + "...";
        }

        private static Dictionary<int, string> BuildExifTagMap()
        {
            Dictionary<int, string> map = new Dictionary<int, string>();
            map[0x0000] = "GPSVersionID";
            map[0x0001] = "GPSLatitudeRef";
            map[0x0002] = "GPSLatitude";
            map[0x0003] = "GPSLongitudeRef";
            map[0x0004] = "GPSLongitude";
            map[0x0005] = "GPSAltitudeRef";
            map[0x0006] = "GPSAltitude";
            map[0x0007] = "GPSTimeStamp";
            map[0x001D] = "GPSDateStamp";
            map[0x010E] = "ImageDescription";
            map[0x010F] = "CameraMake";
            map[0x0110] = "CameraModel";
            map[0x0112] = "Orientation";
            map[0x0131] = "Software";
            map[0x0132] = "DateTime";
            map[0x013B] = "Artist";
            map[0x013C] = "HostComputer";
            map[0x8298] = "Copyright";
            map[0x829A] = "ExposureTime";
            map[0x829D] = "FNumber";
            map[0x8827] = "ISOSpeedRatings";
            map[0x9003] = "DateTimeOriginal";
            map[0x9004] = "DateTimeDigitized";
            map[0x920A] = "FocalLength";
            map[0x9286] = "UserComment";
            map[0x9C9B] = "XPTitle";
            map[0x9C9C] = "XPComment";
            map[0x9C9D] = "XPAuthor";
            map[0x9C9E] = "XPKeywords";
            map[0x9C9F] = "XPSubject";
            map[0xA430] = "CameraOwnerName";
            map[0xA431] = "BodySerialNumber";
            map[0xA432] = "LensSpecification";
            map[0xA433] = "LensMake";
            map[0xA434] = "LensModel";
            return map;
        }
    }
}
