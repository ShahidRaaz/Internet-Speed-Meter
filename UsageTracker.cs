using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace InternetSpeedMeter
{
    public class DailyUsage
    {
        public long DownBytes { get; set; }
        public long UpBytes { get; set; }
    }

    public class UsageTracker
    {
        private static readonly string StorageDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "InternetSpeedMeter");

        private static readonly string StoragePath = Path.Combine(StorageDir, "usage_history.json");

        private readonly object _lock = new();
        private Dictionary<string, DailyUsage> _history = new();
        private DateTime _lastSaveTime = DateTime.UtcNow;
        private bool _isDirty = false;

        public UsageTracker()
        {
            Load();
        }

        private void Load()
        {
            lock (_lock)
            {
                try
                {
                    if (File.Exists(StoragePath))
                    {
                        string json = File.ReadAllText(StoragePath);
                        var loaded = JsonSerializer.Deserialize<Dictionary<string, DailyUsage>>(json);
                        if (loaded != null)
                        {
                            _history = loaded;
                        }
                    }
                }
                catch
                {
                    _history = new Dictionary<string, DailyUsage>();
                }
            }
        }

        public void AddUsage(long downBytes, long upBytes)
        {
            if (downBytes <= 0 && upBytes <= 0) return;

            lock (_lock)
            {
                string todayKey = DateTime.Today.ToString("yyyy-MM-dd");
                if (!_history.TryGetValue(todayKey, out var entry))
                {
                    entry = new DailyUsage();
                    _history[todayKey] = entry;
                }

                entry.DownBytes += downBytes;
                entry.UpBytes += upBytes;
                _isDirty = true;

                if ((DateTime.UtcNow - _lastSaveTime).TotalSeconds >= 10)
                {
                    SaveInternal();
                }
            }
        }

        public (long Down, long Up) GetDayUsage(DateTime date)
        {
            lock (_lock)
            {
                string key = date.ToString("yyyy-MM-dd");
                if (_history.TryGetValue(key, out var entry))
                {
                    return (entry.DownBytes, entry.UpBytes);
                }
                return (0, 0);
            }
        }

        public (long Down, long Up) GetMonthUsage(DateTime date)
        {
            lock (_lock)
            {
                string prefix = date.ToString("yyyy-MM-");
                long totalDown = 0;
                long totalUp = 0;

                foreach (var kvp in _history)
                {
                    if (kvp.Key.StartsWith(prefix, StringComparison.Ordinal))
                    {
                        totalDown += kvp.Value.DownBytes;
                        totalUp += kvp.Value.UpBytes;
                    }
                }

                return (totalDown, totalUp);
            }
        }

        public void Save()
        {
            lock (_lock)
            {
                if (_isDirty)
                {
                    SaveInternal();
                }
            }
        }

        private void SaveInternal()
        {
            try
            {
                Directory.CreateDirectory(StorageDir);
                string json = JsonSerializer.Serialize(_history, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(StoragePath, json);
                _isDirty = false;
                _lastSaveTime = DateTime.UtcNow;
            }
            catch { }
        }
    }
}
