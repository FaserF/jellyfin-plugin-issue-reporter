using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.IssueReporter.Configuration;
using Jellyfin.Plugin.IssueReporter.Models;

namespace Jellyfin.Plugin.IssueReporter.Services;

public sealed class ErrorFilterService
{
    private static readonly List<Regex> NetworkRegexes = SharedSpecLoader.CompilePatterns(SharedSpecLoader.ErrorFilters.Network);
    private static readonly List<Regex> AuthRegexes = SharedSpecLoader.CompilePatterns(SharedSpecLoader.ErrorFilters.Auth);
    private static readonly List<Regex> RateLimitRegexes = SharedSpecLoader.CompilePatterns(SharedSpecLoader.ErrorFilters.RateLimit);
    private static readonly List<Regex> LifecycleRegexes = SharedSpecLoader.CompilePatterns(SharedSpecLoader.ErrorFilters.Lifecycle);

    private static readonly Regex ExternalMetadataNotFoundRegex = new(
        @"(?:Tvdb\w*Provider|TheTVDB|TheMovieDb|Omdb).*(?:not found|404|""status""\s*:\s*""failure""|SeriesException|EpisodesException)|(?:Series|Episode)\s+[^\r\n]*not found for series|Error in [""']?(?:TheTVDB|The Open Movie Database|MusicBrainz|TheMovieDb)[""']? for |Failed to retrieve episode(?: images)? for series|TheIntroDB API error response",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex StrmProbeErrorRegex = new(
        @"Error in [""']?Probe Provider[""']? for [""']?[^\r\n""']+\.strm[""']?|(?:FileNotFoundException|FfmpegException).*\.strm\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex LocalMediaNoiseRegex = new(
        @"Could not find (?:file|a part of the path) ['""]?[^\r\n'""]+[\\/](?:backdrop|folder|poster|fanart|logo|banner|thumb|landscape|clearart|clearlogo|disc)(?:-\d+)?\.(?:jpg|jpeg|png|webp)|Could not find (?:file|a part of the path) ['""]?/data/|DirectoryNotFoundException.*/data/|Library folder [""'][^""']+[""'] is inaccessible or empty|MediaBrowser\.Common\.FfmpegException|Error in [""']?Probe Provider[""']? for (?![^\r\n]*\.strm\b)|ffprobe failed\s*-\s*streams and format are both null|Error extracting chapter images|Error reading existing nfo",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex TransientDatabaseNoiseRegex = new(
        @"An error occurred using the connection to database|DbUpdateConcurrencyException|Npgsql\.NpgsqlException.*(?:Failed to connect|Timeout|reading from stream)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private List<Regex> _customRegexes = new();

    public void UpdateConfig(PluginConfiguration config)
    {
        var list = new List<Regex>();
        foreach (var line in (config.CustomIgnorePatterns ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            try
            {
                list.Add(new Regex(trimmed, RegexOptions.IgnoreCase | RegexOptions.Compiled));
            }
            catch (ArgumentException)
            {
                // Ignore invalid user regex without crashing pipeline
            }
        }

        _customRegexes = list;
    }

    public (bool Ignore, string Reason) ShouldIgnore(LogEvent ev, PluginConfiguration config, TargetOverride? targetOverride = null)
    {
        var blob = $"{ev.ExceptionType} {ev.Message} {ev.ExceptionText}";

        if (config.IgnoreNetworkErrors && NetworkRegexes.Exists(rx => rx.IsMatch(blob)))
        {
            return (true, "network_error");
        }

        if (config.IgnoreAuthErrors && AuthRegexes.Exists(rx => rx.IsMatch(blob)))
        {
            return (true, "auth_error");
        }

        if (config.IgnoreRateLimitErrors && RateLimitRegexes.Exists(rx => rx.IsMatch(blob)))
        {
            return (true, "rate_limit_error");
        }

        if (config.IgnoreLifecycleErrors && LifecycleRegexes.Exists(rx => rx.IsMatch(blob)))
        {
            return (true, "lifecycle_cancellation");
        }

        if (config.IgnoreNetworkErrors && TransientDatabaseNoiseRegex.IsMatch(blob))
        {
            return (true, "transient_database_error");
        }

        if (config.IgnoreExternalMetadataNotFound && ExternalMetadataNotFoundRegex.IsMatch(blob))
        {
            return (true, "external_metadata_not_found");
        }

        if (config.IgnoreStrmProbeErrors && StrmProbeErrorRegex.IsMatch(blob))
        {
            return (true, "strm_probe_error");
        }

        if (config.IgnoreLocalMediaNoise && LocalMediaNoiseRegex.IsMatch(blob))
        {
            return (true, "local_media_noise");
        }

        foreach (var rx in _customRegexes)
        {
            if (rx.IsMatch(blob))
            {
                return (true, "custom_ignore_pattern");
            }
        }

        if (targetOverride?.IgnorePatterns != null)
        {
            foreach (var pat in targetOverride.IgnorePatterns)
            {
                if (string.IsNullOrWhiteSpace(pat))
                {
                    continue;
                }

                try
                {
                    if (Regex.IsMatch(blob, pat, RegexOptions.IgnoreCase))
                    {
                        return (true, "target_ignore_pattern");
                    }
                }
                catch (ArgumentException)
                {
                    // Skip malformed per-target regex
                }
            }
        }

        return (false, string.Empty);
    }
}
