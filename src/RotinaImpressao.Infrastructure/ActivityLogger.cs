using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using RotinaImpressao.Core.Interfaces;
using RotinaImpressao.Core.Models;

namespace RotinaImpressao.Infrastructure;

public sealed class ActivityLogger : IActivityLogger
{
    private readonly object _fileLock = new();
    private readonly LinkedList<ActivityLogEntry> _entries = new();
    private const int MaxMemoryEntries = 500;
    private readonly string _logDirectory;

    public ActivityLogger(string? logDirectory = null)
    {
        _logDirectory = string.IsNullOrWhiteSpace(logDirectory) ? AppPaths.LogsDirectory : logDirectory;
        Directory.CreateDirectory(_logDirectory);
        LoadRecentFromDisk();
    }

    public string GetLogFilePath()
    {
        return Path.Combine(_logDirectory, $"rotinaimpressao-{DateTime.Now:yyyyMMdd}.log");
    }

    public void Log(string level, string category, string action, string message, string? printerName = null, bool isAdminOperation = false)
    {
        var entry = new ActivityLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Level = level,
            Category = category,
            Action = action,
            Message = message,
            PrinterName = printerName,
            UserName = Environment.UserName,
            IsAdminOperation = isAdminOperation
        };

        lock (_fileLock)
        {
            _entries.AddFirst(entry);
            while (_entries.Count > MaxMemoryEntries)
            {
                _entries.RemoveLast();
            }

            try
            {
                var line = JsonSerializer.Serialize(entry);
                File.AppendAllText(GetLogFilePath(), line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Never crash application due to log file write issues
            }
        }
    }

    public void Info(string category, string action, string message, string? printerName = null) =>
        Log("Info", category, action, message, printerName);

    public void Success(string category, string action, string message, string? printerName = null, bool isAdminOperation = false) =>
        Log("Success", category, action, message, printerName, isAdminOperation);

    public void Warning(string category, string action, string message, string? printerName = null) =>
        Log("Warning", category, action, message, printerName);

    public void Error(string category, string action, string message, string? printerName = null, Exception? ex = null)
    {
        var fullMsg = ex is null ? message : $"{message} ({ex.Message})";
        Log("Error", category, action, fullMsg, printerName);
    }

    public IReadOnlyList<ActivityLogEntry> GetRecent(int maxCount = 200, string? printerFilter = null)
    {
        lock (_fileLock)
        {
            IEnumerable<ActivityLogEntry> query = _entries;
            if (!string.IsNullOrWhiteSpace(printerFilter))
            {
                query = query.Where(e =>
                    string.Equals(e.PrinterName, printerFilter, StringComparison.OrdinalIgnoreCase));
            }
            return query.Take(Math.Clamp(maxCount, 1, MaxMemoryEntries)).ToList();
        }
    }

    public void Clear()
    {
        lock (_fileLock)
        {
            _entries.Clear();
        }
    }

    private void LoadRecentFromDisk()
    {
        try
        {
            var path = GetLogFilePath();
            if (!File.Exists(path)) return;

            var lines = File.ReadLines(path, Encoding.UTF8).TakeLast(150);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                try
                {
                    var item = JsonSerializer.Deserialize<ActivityLogEntry>(line);
                    if (item is not null)
                    {
                        _entries.AddFirst(item);
                    }
                }
                catch
                {
                    // Skip malformed line
                }
            }
        }
        catch
        {
            // Ignore initial log load failures
        }
    }
}
