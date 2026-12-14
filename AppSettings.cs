using System;
using System.IO;
using System.Text.Json;

namespace ToshiaScroll
{
    /// <summary>
    /// Persistent user settings stored under %AppData%\ToshiaScroll\settings.json.
    /// </summary>
    internal sealed class AppSettings
    {
        internal const double MinSpriteSize = 40.0;
        internal const double MaxSpriteSize = 360.0;
        internal const double MinSpeed = 30.0;
        internal const double MaxSpeed = 400.0;

        private static readonly JsonSerializerOptions SerializerOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
        };

        public double SpriteSize { get; set; } = 120.0;
        public double SpeedPxPerSec { get; set; } = 120.0;
        public bool IsTopmost { get; set; } = true;
        public bool IsClickThrough { get; set; }
        public bool RandomMonitor { get; set; }
        public string MonitorDeviceName { get; set; } = string.Empty;

        private static string GetSettingsFilePath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "ToshiaScroll", "settings.json");
        }

        internal static AppSettings Load()
        {
            try
            {
                string path = GetSettingsFilePath();
                if (!File.Exists(path))
                {
                    return new AppSettings();
                }

                string json = File.ReadAllText(path);
                AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
                if (loaded == null)
                {
                    return new AppSettings();
                }

                loaded.SpriteSize = Math.Clamp(loaded.SpriteSize, MinSpriteSize, MaxSpriteSize);
                loaded.SpeedPxPerSec = Math.Clamp(loaded.SpeedPxPerSec, MinSpeed, MaxSpeed);
                loaded.MonitorDeviceName ??= string.Empty;
                return loaded;
            }
            catch
            {
                return new AppSettings();
            }
        }

        internal void Save()
        {
            try
            {
                string path = GetSettingsFilePath();
                string? directory = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string json = JsonSerializer.Serialize(this, SerializerOptions);
                File.WriteAllText(path, json);
            }
            catch
            {
                // Ignore persistence errors (e.g. read-only profile) so the mascot keeps running.
            }
        }
    }
}
