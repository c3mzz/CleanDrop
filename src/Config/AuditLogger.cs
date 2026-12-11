using System;
using System.IO;
using System.Text;

namespace CleanDrop.Config
{
    public class AuditLogger
    {
        private readonly object _sync = new object();
        private readonly string _logPath;

        public string LogPath
        {
            get { return _logPath; }
        }

        public AuditLogger()
            : this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "cleandrop.log"))
        {
        }

        public AuditLogger(string logPath)
        {
            _logPath = logPath;
        }

        public void Log(string eventName, string details)
        {
            try
            {
                string stamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                string line = string.IsNullOrEmpty(details)
                    ? string.Format("[{0}] {1}", stamp, eventName)
                    : string.Format("[{0}] {1} {2}", stamp, eventName, details);

                lock (_sync)
                {
                    string dir = Path.GetDirectoryName(_logPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch
            {
                // Audit logging must never crash the utility
            }
        }

        public static string Quote(string value)
        {
            if (value == null)
            {
                return "\"\"";
            }
            return "\"" + value.Replace("\"", "'").Replace("\r", " ").Replace("\n", " ") + "\"";
        }
    }
}
