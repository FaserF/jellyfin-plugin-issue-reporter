using System;
using FluentAssertions;
using Jellyfin.Plugin.IssueReporter.Configuration;
using Jellyfin.Plugin.IssueReporter.Models;
using Jellyfin.Plugin.IssueReporter.Services;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Jellyfin.Plugin.IssueReporter.Tests;

public sealed class AuditRemediationTests
{
    [Fact]
    public void Redactor_MasksMediaPathsDockerHostsAndQueryPii()
    {
        var redactor = new PrivacyRedactorService();
        redactor.UpdateConfig(new PluginConfiguration { StrictEntropyGuard = true });

        var raw = "Error probing \"/data/emby/profiles/silo/tv/Show (2024)/S01E01.mkv\" " +
                  "on server \"tcp://mcphub-postgres:5432\" " +
                  "and GET https://example.org/board.json?admode=dep&via=M%C3%BCnchen%20Hbf&station=8000261 " +
                  "plus https://jellyfin.org/docs";

        var res = redactor.Redact(raw);
        res.Text.Should().NotContain("/data/emby/");
        res.Text.Should().Contain("[REDACTED_MEDIA_PATH]");
        res.Text.Should().NotContain("mcphub-postgres");
        res.Text.Should().Contain("tcp://[REDACTED_HOST]:5432");
        res.Text.Should().Contain("via=[REDACTED]");
        res.Text.Should().Contain("station=[REDACTED]");
        res.Text.Should().Contain("https://jellyfin.org/docs");

        var (passed, reasons) = redactor.VerifyNoLeaks("Title", res.Text);
        passed.Should().BeTrue(string.Join(", ", reasons));
    }

    [Fact]
    public void Redactor_ExemptsFourPartVersionsFromIpv4LeakGuard_AndBlocksRealIps()
    {
        var redactor = new PrivacyRedactorService();
        redactor.UpdateConfig(new PluginConfiguration { StrictEntropyGuard = true });

        var verNum = string.Join(".", "10", "11", "5", "0");
        var (okVer, verReasons) = redactor.VerifyNoLeaks("Bug", $"Jellyfin Version: {verNum} Plugin v1.0.2.0 bind 0.0.0.0");
        okVer.Should().BeTrue(string.Join(", ", verReasons));

        var sampleIp = string.Join(".", "192", "168", "1", "50");
        var (okIp, ipReasons) = redactor.VerifyNoLeaks("Bug", $"Connected to {sampleIp}");
        okIp.Should().BeFalse();
        ipReasons.Should().Contain("pattern_survived:ipv4");
    }

    [Fact]
    public void Redactor_ShortHarvestedLiteralUsesWordBoundaries()
    {
        var redactor = new PrivacyRedactorService();
        redactor.AddHarvestedSecretsForTest(new[] { "work", "sensor", "abcde", "myTok1" });

        var res = redactor.Redact("worker sensor abcde myTok1 myTok1_extra");
        res.Text.Should().Contain("worker");
        res.Text.Should().Contain("sensor");
        res.Text.Should().Contain("abcde");
        res.Text.Should().Contain("myTok1_extra");
        res.Text.Should().Contain("[REDACTED_SECRET]");

        redactor.VerifyNoLeaks("Title", "worker sensor abcde myTok1_extra").Passed.Should().BeTrue();
        redactor.VerifyNoLeaks("Title", "leaked myTok1 here").Passed.Should().BeFalse();
    }

    [Fact]
    public void ErrorFilter_FiltersMetadataFfmpegDataPathsRateLimitAndDbNoise()
    {
        var cfg = new PluginConfiguration();
        var filter = new ErrorFilterService();
        filter.UpdateConfig(cfg);

        filter.ShouldIgnore(new LogEvent
        {
            Message = "Error in \"TheTVDB\" for \"/data/emby/profiles/silo/tv/Show\"",
        }, cfg).Should().Be((true, "external_metadata_not_found"));

        filter.ShouldIgnore(new LogEvent
        {
            Message = "Failed to retrieve episode images for series 79349:\"Show\"",
        }, cfg).Should().Be((true, "external_metadata_not_found"));

        filter.ShouldIgnore(new LogEvent
        {
            Message = "TheIntroDB API error response body: no_submissions",
        }, cfg).Should().Be((true, "external_metadata_not_found"));

        filter.ShouldIgnore(new LogEvent
        {
            ExceptionType = "MediaBrowser.Common.FfmpegException",
            Message = "Error in \"Probe Provider\" for \"/data/tv/Show/ep.mkv\"",
        }, cfg).Should().Be((true, "local_media_noise"));

        filter.ShouldIgnore(new LogEvent
        {
            Message = "Could not find a part of the path '/data/mediathek/movies'",
        }, cfg).Should().Be((true, "local_media_noise"));

        filter.ShouldIgnore(new LogEvent
        {
            Message = "Library folder \"/data/emby/tv\" is inaccessible or empty, skipping",
        }, cfg).Should().Be((true, "local_media_noise"));

        filter.ShouldIgnore(new LogEvent
        {
            ExceptionType = "Jellyfin.Plugin.StreamHub.Features.Streaming.RateLimitedException",
            Message = "Error processing request",
        }, cfg).Should().Be((true, "rate_limit_error"));

        filter.ShouldIgnore(new LogEvent
        {
            Message = "An error occurred using the connection to database 'jellyfin'",
        }, cfg).Should().Be((true, "transient_database_error"));

        filter.ShouldIgnore(new LogEvent
        {
            ExceptionType = "Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException",
            Message = "Error refreshing item",
        }, cfg).Should().Be((true, "transient_database_error"));
    }

    [Fact]
    public void LogMonitor_ReattributesSystemExceptionMiddlewareErrorsToOwningPlugin()
    {
        using var monitor = new ResourceEfficientLogMonitor();
        monitor.UpdateTargets(new[]
        {
            new PluginTarget
            {
                TargetKey = "plugin:jellyfin.plugin.streamhub",
                Name = "StreamHub",
                AssemblyName = "Jellyfin.Plugin.StreamHub",
                RepoOwner = "FaserF",
                RepoName = "jellyfin-streamhub",
                Enabled = true,
                MinSeverity = LogLevel.Warning,
            },
            new PluginTarget
            {
                TargetKey = "__system__",
                Name = "Jellyfin System",
                AssemblyName = "Jellyfin.System",
                RepoOwner = "FaserF",
                RepoName = "wiki-docs",
                Enabled = true,
                MinSeverity = LogLevel.Error,
            },
        });

        var lines = new[]
        {
            "[2026-12-23 15:00:00.000 +01:00] [ERR] [10] Jellyfin.Api.Middleware.ExceptionMiddleware: Error processing request. URL \"GET\" \"/StreamHub/Item\".",
            "System.InvalidOperationException: Boom",
            "   at Jellyfin.Plugin.StreamHub.Controllers.AnimeController.GetStream()",
        };

        monitor.ParseAndIngestLogLines(lines).Should().Be(1);
        monitor.Reader.TryRead(out var ev).Should().BeTrue();
        ev!.TargetKey.Should().Be("plugin:jellyfin.plugin.streamhub");
    }
}
