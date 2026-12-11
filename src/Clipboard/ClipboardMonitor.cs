using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace CleanDrop.ClipboardGuard
{
    public enum ClipboardContentKind
    {
        Empty = 0,
        Text = 1,
        Image = 2,
        FileDrop = 3,
        Other = 4
    }

    public class ClipboardSnapshot : IDisposable
    {
        public uint SequenceNumber { get; set; }
        public ClipboardContentKind Kind { get; set; }
        public string Summary { get; set; }
        public int TextLength { get; set; }
        public Bitmap ImageClone { get; set; }
        public string[] FilePaths { get; set; }

        public void Dispose()
        {
            if (ImageClone != null)
            {
                ImageClone.Dispose();
                ImageClone = null;
            }
        }
    }

    public class ClipboardMonitor : NativeWindow, IDisposable
    {
        private const int WM_CLIPBOARDUPDATE = 0x031D;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern uint RegisterClipboardFormat(string lpszFormat);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GlobalFree(IntPtr hMem);

        private const uint GMEM_MOVEABLE = 0x0002;

        private bool _listening;
        private bool _disposed;
        private int _suppressEvents;
        private uint _lastObservedSequence;

        public event Action<ClipboardSnapshot> ClipboardChanged;

        public ClipboardMonitor()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "CleanDropClipboardListener";
            cp.Width = 0;
            cp.Height = 0;
            CreateHandle(cp);

            _lastObservedSequence = GetClipboardSequenceNumber();
            _listening = AddClipboardFormatListener(Handle);
        }

        public bool IsListening
        {
            get { return _listening; }
        }

        public uint CurrentSequenceNumber
        {
            get { return GetClipboardSequenceNumber(); }
        }

        public ClipboardSnapshot CaptureSnapshot()
        {
            ClipboardSnapshot snap = new ClipboardSnapshot();
            snap.SequenceNumber = GetClipboardSequenceNumber();
            snap.Kind = ClipboardContentKind.Empty;
            snap.Summary = "Empty";

            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    snap.SequenceNumber = GetClipboardSequenceNumber();
                    IDataObject data = Clipboard.GetDataObject();
                    if (data == null)
                    {
                        return snap;
                    }

                    // Prioritize FileDrop when existing files/folders are present so apps that
                    // place both CF_HDROP and a bitmap/text preview still expose the real files.
                    string[] dropPaths = ExtractFileDropPaths(data);
                    if (dropPaths != null && dropPaths.Length > 0)
                    {
                        snap.Kind = ClipboardContentKind.FileDrop;
                        snap.FilePaths = dropPaths;
                        string singleName = dropPaths.Length == 1 ? Path.GetFileName(dropPaths[0]) : null;
                        snap.Summary = (dropPaths.Length == 1 && !string.IsNullOrEmpty(singleName))
                            ? string.Format("File ({0})", singleName)
                            : string.Format("Files ({0})", dropPaths.Length);
                        return snap;
                    }

                    if (Clipboard.ContainsImage())
                    {
                        Image img = null;
                        try
                        {
                            img = Clipboard.GetImage();
                        }
                        catch (ExternalException)
                        {
                            throw;
                        }
                        catch
                        {
                            img = null;
                        }

                        if (img != null)
                        {
                            using (img)
                            {
                                snap.Kind = ClipboardContentKind.Image;
                                snap.ImageClone = new Bitmap(img);
                                snap.Summary = string.Format("Image ({0}x{1})", img.Width, img.Height);
                                return snap;
                            }
                        }
                    }

                    if (Clipboard.ContainsText())
                    {
                        string txt = Clipboard.GetText();
                        snap.Kind = ClipboardContentKind.Text;
                        snap.TextLength = txt == null ? 0 : txt.Length;
                        snap.Summary = string.Format("Text ({0} chars)", snap.TextLength);
                        return snap;
                    }

                    string[] formats = data.GetFormats();
                    if (formats != null && formats.Length > 0)
                    {
                        snap.Kind = ClipboardContentKind.Other;
                        snap.Summary = string.Format("Other ({0} format(s))", formats.Length);
                    }
                    return snap;
                }
                catch (ExternalException)
                {
                    Thread.Sleep(25);
                }
                catch
                {
                    return snap;
                }
            }

            return snap;
        }

        private static string[] ExtractFileDropPaths(IDataObject data)
        {
            if (data == null)
            {
                return null;
            }

            string[] raw = null;
            if (data.GetDataPresent(DataFormats.FileDrop, true))
            {
                raw = data.GetData(DataFormats.FileDrop, true) as string[];
            }

            if ((raw == null || raw.Length == 0) && Clipboard.ContainsFileDropList())
            {
                StringCollection col = Clipboard.GetFileDropList();
                if (col != null && col.Count > 0)
                {
                    raw = new string[col.Count];
                    col.CopyTo(raw, 0);
                }
            }

            if (raw == null || raw.Length == 0)
            {
                return null;
            }

            List<string> existingFiles = new List<string>();
            List<string> existingDirs = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < raw.Length; i++)
            {
                string item = raw[i];
                if (string.IsNullOrEmpty(item))
                {
                    continue;
                }
                string trimmed = item.Trim();
                if (trimmed.Length == 0 || !seen.Add(trimmed))
                {
                    continue;
                }
                if (File.Exists(trimmed))
                {
                    existingFiles.Add(trimmed);
                }
                else if (Directory.Exists(trimmed))
                {
                    existingDirs.Add(trimmed);
                }
            }

            if (existingFiles.Count > 0)
            {
                if (existingDirs.Count > 0)
                {
                    existingFiles.AddRange(existingDirs);
                }
                return existingFiles.ToArray();
            }

            if (existingDirs.Count > 0)
            {
                return existingDirs.ToArray();
            }

            return null;
        }

        public bool ClearClipboard()
        {
            if (_disposed)
            {
                return false;
            }

            Interlocked.Increment(ref _suppressEvents);
            try
            {
                for (int attempt = 0; attempt < 8; attempt++)
                {
                    if (OpenClipboard(Handle))
                    {
                        bool ok = false;
                        try
                        {
                            ok = EmptyClipboard();
                        }
                        finally
                        {
                            CloseClipboard();
                        }
                        if (ok)
                        {
                            _lastObservedSequence = GetClipboardSequenceNumber();
                            return true;
                        }
                    }
                    Thread.Sleep(25);
                }
                return false;
            }
            finally
            {
                Interlocked.Decrement(ref _suppressEvents);
            }
        }

        public bool SetClipboardImageClean(Bitmap bmp)
        {
            if (_disposed || bmp == null)
            {
                return false;
            }

            Interlocked.Increment(ref _suppressEvents);
            try
            {
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    try
                    {
                        DataObject dobj = new DataObject();
                        dobj.SetData(DataFormats.Bitmap, true, new Bitmap(bmp));
                        AttachHistoryExclusionFormats(dobj);

                        Clipboard.SetDataObject(dobj, true, 5, 25);
                        ApplyHistoryExclusionFlagsIfNeeded();
                        _lastObservedSequence = GetClipboardSequenceNumber();
                        return true;
                    }
                    catch (ExternalException)
                    {
                        Thread.Sleep(30);
                    }
                    catch
                    {
                        return false;
                    }
                }
                return false;
            }
            finally
            {
                Interlocked.Decrement(ref _suppressEvents);
            }
        }

        public bool CopyFilesToClipboard(string[] filePaths)
        {
            if (_disposed || filePaths == null || filePaths.Length == 0)
            {
                return false;
            }

            StringCollection list = new StringCollection();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < filePaths.Length; i++)
            {
                string p = filePaths[i];
                if (string.IsNullOrEmpty(p))
                {
                    continue;
                }
                string full;
                try
                {
                    full = Path.GetFullPath(p.Trim());
                }
                catch
                {
                    continue;
                }
                if (File.Exists(full) && seen.Add(full))
                {
                    list.Add(full);
                }
            }

            if (list.Count == 0)
            {
                return false;
            }

            Interlocked.Increment(ref _suppressEvents);
            try
            {
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    try
                    {
                        DataObject dobj = new DataObject();
                        dobj.SetFileDropList(list);
                        AttachHistoryExclusionFormats(dobj);

                        Clipboard.SetDataObject(dobj, true, 5, 25);
                        ApplyHistoryExclusionFlagsIfNeeded();
                        _lastObservedSequence = GetClipboardSequenceNumber();
                        return true;
                    }
                    catch (ExternalException)
                    {
                        Thread.Sleep(30);
                    }
                    catch
                    {
                        return false;
                    }
                }
                return false;
            }
            finally
            {
                Interlocked.Decrement(ref _suppressEvents);
            }
        }

        public bool CopyFileToClipboard(string filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return false;
            }
            return CopyFilesToClipboard(new string[] { filePath });
        }

        private static void AttachHistoryExclusionFormats(DataObject dobj)
        {
            dobj.SetData("ExcludeClipboardContentFromMonitorProcessing", false, new MemoryStream(BitConverter.GetBytes(1)));
            dobj.SetData("CanIncludeInClipboardHistory", false, new MemoryStream(BitConverter.GetBytes(0)));
            dobj.SetData("CanUploadClipboardContentToCloud", false, new MemoryStream(BitConverter.GetBytes(0)));
        }

        private void ApplyHistoryExclusionFlagsIfNeeded()
        {
            // Also ensure native DWORD clipboard formats are present for Win+V history suppression
            uint fmtExclude = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
            uint fmtHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
            uint fmtCloud = RegisterClipboardFormat("CanUploadClipboardContentToCloud");

            if (OpenClipboard(Handle))
            {
                try
                {
                    if (fmtExclude != 0) SetDwordClipboardFormat(fmtExclude, 1);
                    if (fmtHistory != 0) SetDwordClipboardFormat(fmtHistory, 0);
                    if (fmtCloud != 0) SetDwordClipboardFormat(fmtCloud, 0);
                }
                finally
                {
                    CloseClipboard();
                }
            }
        }

        private static void SetDwordClipboardFormat(uint format, int value)
        {
            IntPtr hMem = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)4);
            if (hMem == IntPtr.Zero)
            {
                return;
            }
            IntPtr ptr = GlobalLock(hMem);
            if (ptr == IntPtr.Zero)
            {
                GlobalFree(hMem);
                return;
            }
            try
            {
                Marshal.WriteInt32(ptr, value);
            }
            finally
            {
                GlobalUnlock(hMem);
            }
            if (SetClipboardData(format, hMem) == IntPtr.Zero)
            {
                GlobalFree(hMem);
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_CLIPBOARDUPDATE)
            {
                if (!_disposed)
                {
                    uint seq = GetClipboardSequenceNumber();
                    if (Volatile.Read(ref _suppressEvents) == 0 && seq != _lastObservedSequence)
                    {
                        _lastObservedSequence = seq;
                        Action<ClipboardSnapshot> handler = ClipboardChanged;
                        if (handler != null)
                        {
                            ClipboardSnapshot snap = CaptureSnapshot();
                            _lastObservedSequence = snap.SequenceNumber;
                            handler(snap);
                        }
                    }
                }
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_listening && Handle != IntPtr.Zero)
            {
                RemoveClipboardFormatListener(Handle);
                _listening = false;
            }
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }
}
