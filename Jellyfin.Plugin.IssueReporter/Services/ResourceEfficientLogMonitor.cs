using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Channels;
using Jellyfin.Plugin.IssueReporter.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.IssueReporter.Services;

public sealed class ResourceEfficientLogMonitor : ILoggerProvider
{
    public static readonly AsyncLocal<bool> InReporterPipeline = new();

    private const int MaxQueueSize = 250;
    private readonly Channel<LogEvent> _channel = Channel.CreateBounded<LogEvent>(new BoundedChannelOptions(MaxQueueSize)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleReader = true,
        SingleWriter = false,
    });

    private static readonly Regex JellyfinLogLineRegex = new(
        @"^\[(?<ts>[^\]]+)\]\s+\[(?<lvl>WRN|ERR|FTL|INF|DBG|VRB)\]\s+\[\d+\]\s+(?<cat>[^:\s]+):\s*(?<msg>.*)$",
        RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    private sealed record SystemRoute(string TargetKey, LogLevel MinLevel, bool IncludeCore, bool IncludeUnmapped);

    private volatile Dictionary<string, (string TargetKey, LogLevel MinLevel)> _assemblyRoutes = new(StringComparer.OrdinalIgnoreCase);
    private volatile SystemRoute? _systemRoute;
    private long _eventsCaptured;

    public ChannelReader<LogEvent> Reader => _channel.Reader;
    public long EventsCaptured => Interlocked.Read(ref _eventsCaptured);

    public void UpdateTargets(IEnumerable<PluginTarget> targets, Configuration.PluginConfiguration? config = null)
    {
        var next = new Dictionary<string, (string TargetKey, LogLevel MinLevel)>(StringComparer.OrdinalIgnoreCase);
        SystemRoute? sys = null;
        foreach (var t in targets)
        {
            if (!t.Enabled || string.IsNullOrWhiteSpace(t.FullRepo))
            {
                continue;
            }

            if (string.Equals(t.TargetKey, "__system__", StringComparison.OrdinalIgnoreCase))
            {
                sys = new SystemRoute(t.TargetKey, t.MinSeverity, config?.SystemErrorIncludeJellyfinCore ?? true, config?.SystemErrorIncludeUnmappedPlugins ?? true);
                continue;
            }

            if (!string.IsNullOrWhiteSpace(t.AssemblyName))
            {
                next[t.AssemblyName] = (t.TargetKey, t.MinSeverity);
            }

            if (!string.IsNullOrWhiteSpace(t.Name))
            {
                next[t.Name] = (t.TargetKey, t.MinSeverity);
            }
        }

        _assemblyRoutes = next;
        _systemRoute = sys;
    }

    public ILogger CreateLogger(string categoryName) => new FastPathPluginLogger(this, categoryName);

    public void Dispose()
    {
        _channel.Writer.TryComplete();
    }

    public bool TryResolveTarget(string categoryName, LogLevel level, out string targetKey)
    {
        targetKey = string.Empty;
        if (level < LogLevel.Warning || InReporterPipeline.Value)
        {
            return false;
        }

        var routes = _assemblyRoutes;
        foreach (var kvp in routes)
        {
            if (categoryName.StartsWith(kvp.Key, StringComparison.OrdinalIgnoreCase))
            {
                if (level < kvp.Value.MinLevel)
                {
                    return false;
                }

                targetKey = kvp.Value.TargetKey;
                return true;
            }
        }

        var sys = _systemRoute;
        if (sys is not null && level >= sys.MinLevel &&
            !categoryName.StartsWith("Jellyfin.Plugin.IssueReporter", StringComparison.OrdinalIgnoreCase))
        {
            bool isCore = categoryName.StartsWith("Emby.", StringComparison.OrdinalIgnoreCase)
                || categoryName.StartsWith("Jellyfin.", StringComparison.OrdinalIgnoreCase)
                || categoryName.StartsWith("MediaBrowser.", StringComparison.OrdinalIgnoreCase)
                || categoryName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase);

            if ((isCore && sys.IncludeCore) || (!isCore && sys.IncludeUnmapped))
            {
                targetKey = sys.TargetKey;
                return true;
            }
        }

        return false;
    }

    private string ResolvePluginFromException(string targetKey, string exceptionType, string exceptionText, string message, LogLevel level)
    {
        if (!string.Equals(targetKey, "__system__", StringComparison.OrdinalIgnoreCase))
        {
            return targetKey;
        }

        var blob = $"{exceptionType}\n{message}\n{exceptionText}";
        foreach (var kvp in _assemblyRoutes.OrderByDescending(k => k.Key.Length))
        {
            if (!kvp.Key.Contains('.', StringComparison.Ordinal) || level < kvp.Value.MinLevel)
            {
                continue;
            }

            if (blob.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
            {
                return kvp.Value.TargetKey;
            }
        }

        return targetKey;
    }

    internal void Enqueue(string targetKey, string categoryName, LogLevel level, string message, Exception? exception)
    {
        // Loop-breaker for self-monitoring: never re-report Leak Guard or internal pipeline notices
        if (categoryName.StartsWith("Jellyfin.Plugin.IssueReporter", StringComparison.OrdinalIgnoreCase) &&
            (message.Contains("Leak Guard", StringComparison.OrdinalIgnoreCase) ||
             message.Contains("Anti-flood breaker", StringComparison.OrdinalIgnoreCase) ||
             message.Contains("GitHub API", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var excText = exception?.ToString() is { Length: > 4000 } s ? s[..4000] : (exception?.ToString() ?? string.Empty);
        var excType = exception?.GetType().Name ?? string.Empty;
        targetKey = ResolvePluginFromException(targetKey, excType, excText, message, level);

        var ev = new LogEvent
        {
            TargetKey = targetKey,
            CategoryName = categoryName,
            Level = level,
            Severity = level >= LogLevel.Critical ? "CRITICAL" : level >= LogLevel.Error ? "ERROR" : "WARNING",
            Message = message.Length > 2000 ? message[..2000] : message,
            ExceptionText = excText,
            ExceptionType = excType,
            TimestampUtc = DateTimeOffset.UtcNow.ToString("O"),
        };

        Interlocked.Increment(ref _eventsCaptured);
        _channel.Writer.TryWrite(ev);
    }

    public int ParseAndIngestLogLines(IEnumerable<string> lines)
    {
        var ingested = 0;
        string? curTarget = null;
        string? curCat = null;
        var curLevel = LogLevel.None;
        string? curMsg = null;
        var excLines = new List<string>();

        void Flush()
        {
            if (curTarget is not null && curCat is not null && curMsg is not null)
            {
                var excText = excLines.Count > 0 ? string.Join(Environment.NewLine, excLines) : string.Empty;
                var excType = excLines.Count > 0
                    ? excLines[0].Split(':', 2)[0].Trim()
                    : string.Empty;
                EnqueueWithExceptionText(curTarget, curCat, curLevel, curMsg, excText, excType);
                ingested++;
            }

            curTarget = null;
            curCat = null;
            curLevel = LogLevel.None;
            curMsg = null;
            excLines.Clear();
        }

        foreach (var line in lines)
        {
            var m = JellyfinLogLineRegex.Match(line);
            if (m.Success)
            {
                Flush();
                var lvl = m.Groups["lvl"].Value switch
                {
                    "WRN" => LogLevel.Warning,
                    "ERR" => LogLevel.Error,
                    "FTL" => LogLevel.Critical,
                    _ => LogLevel.Information,
                };
                var cat = m.Groups["cat"].Value;
                if (TryResolveTarget(cat, lvl, out var targetKey))
                {
                    curTarget = targetKey;
                    curCat = cat;
                    curLevel = lvl;
                    curMsg = m.Groups["msg"].Value;
                }
            }
            else if (curTarget is not null && excLines.Count < 40)
            {
                excLines.Add(line);
            }
        }

        Flush();
        return ingested;
    }

    private void EnqueueWithExceptionText(string targetKey, string categoryName, LogLevel level, string message, string exceptionText, string exceptionType)
    {
        if (categoryName.StartsWith("Jellyfin.Plugin.IssueReporter", StringComparison.OrdinalIgnoreCase) &&
            (message.Contains("Leak Guard", StringComparison.OrdinalIgnoreCase) ||
             message.Contains("Anti-flood breaker", StringComparison.OrdinalIgnoreCase) ||
             message.Contains("GitHub API", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        targetKey = ResolvePluginFromException(targetKey, exceptionType, exceptionText, message, level);

        var ev = new LogEvent
        {
            TargetKey = targetKey,
            CategoryName = categoryName,
            Level = level,
            Severity = level >= LogLevel.Critical ? "CRITICAL" : level >= LogLevel.Error ? "ERROR" : "WARNING",
            Message = message.Length > 2000 ? message[..2000] : message,
            ExceptionText = exceptionText.Length > 4000 ? exceptionText[..4000] : exceptionText,
            ExceptionType = exceptionType,
            TimestampUtc = DateTimeOffset.UtcNow.ToString("O"),
        };

        Interlocked.Increment(ref _eventsCaptured);
        _channel.Writer.TryWrite(ev);
    }

    private sealed class FastPathPluginLogger : ILogger
    {
        private readonly ResourceEfficientLogMonitor _owner;
        private readonly string _category;

        public FastPathPluginLogger(ResourceEfficientLogMonitor owner, string category)
        {
            _owner = owner;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!_owner.TryResolveTarget(_category, logLevel, out var targetKey))
            {
                return;
            }

            var msg = formatter(state, exception);
            if (string.IsNullOrWhiteSpace(msg) && exception is null)
            {
                return;
            }

            _owner.Enqueue(targetKey, _category, logLevel, msg, exception);
        }
    }
}
