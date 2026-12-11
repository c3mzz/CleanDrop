using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;

namespace CleanDrop.Config
{
    public class ConfigStore
    {
        private readonly object _sync = new object();
        private readonly string _baseDir;

        public string ConfigPath
        {
            get { return Path.Combine(_baseDir, "config.json"); }
        }

        public string BackupPath
        {
            get { return Path.Combine(_baseDir, "config.json.bak"); }
        }

        public ConfigStore()
            : this(AppDomain.CurrentDomain.BaseDirectory)
        {
        }

        public ConfigStore(string baseDirectory)
        {
            _baseDir = string.IsNullOrEmpty(baseDirectory)
                ? AppDomain.CurrentDomain.BaseDirectory
                : baseDirectory;
        }

        public AppConfig Load()
        {
            lock (_sync)
            {
                AppConfig cfg = TryLoadFile(ConfigPath);
                if (cfg != null)
                {
                    cfg.Validate();
                    return cfg;
                }

                cfg = TryLoadFile(BackupPath);
                if (cfg != null)
                {
                    cfg.Validate();
                    return cfg;
                }

                AppConfig fresh = new AppConfig();
                fresh.Validate();
                return fresh;
            }
        }

        public void Save(AppConfig config)
        {
            if (config == null)
            {
                return;
            }

            lock (_sync)
            {
                config.Validate();
                Directory.CreateDirectory(_baseDir);

                string tempPath = Path.Combine(_baseDir, "config.json." + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppConfig));
                    using (MemoryStream ms = new MemoryStream())
                    {
                        serializer.WriteObject(ms, config);
                        byte[] bytes = ms.ToArray();
                        File.WriteAllBytes(tempPath, bytes);
                    }

                    if (File.Exists(ConfigPath))
                    {
                        try
                        {
                            File.Replace(tempPath, ConfigPath, BackupPath, true);
                        }
                        catch (FileNotFoundException)
                        {
                            File.Move(tempPath, ConfigPath);
                        }
                    }
                    else
                    {
                        try
                        {
                            File.Move(tempPath, ConfigPath);
                        }
                        catch (IOException)
                        {
                            if (File.Exists(ConfigPath))
                            {
                                File.Replace(tempPath, ConfigPath, BackupPath, true);
                            }
                            else
                            {
                                throw;
                            }
                        }
                    }
                }
                finally
                {
                    try
                    {
                        if (File.Exists(tempPath))
                        {
                            File.Delete(tempPath);
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        private static AppConfig TryLoadFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                byte[] bytes = File.ReadAllBytes(path);
                if (bytes.Length == 0)
                {
                    return null;
                }

                DataContractJsonSerializer serializer = new DataContractJsonSerializer(typeof(AppConfig));
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    return serializer.ReadObject(ms) as AppConfig;
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
