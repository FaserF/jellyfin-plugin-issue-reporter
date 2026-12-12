using System.Collections.Generic;
using FluentAssertions;
using Jellyfin.Plugin.IssueReporter.Configuration;
using Jellyfin.Plugin.IssueReporter.Models;
using Jellyfin.Plugin.IssueReporter.Services;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Jellyfin.Plugin.IssueReporter.Tests;

public class SystemErrorRoutingTests
{
    [Fact]
    public void TryResolveTarget_ShouldPrioritizePluginTargetOverSystemTarget()
    {
        var monitor = new ResourceEfficientLogMonitor();
        var cfg = new PluginConfiguration
        {
            EnableSystemErrorReporting = true,
            SystemErrorRepo = "example/infra-repo",
            SystemErrorMinSeverity = "Error",
            SystemErrorIncludeJellyfinCore = true,
            SystemErrorIncludeUnmappedPlugins = true,
        };

        var targets = new List<PluginTarget>
        {
            new()
            {
                TargetKey = "plugin:streamhub",
                Name = "StreamHub",
                AssemblyName = "Jellyfin.Plugin.StreamHub",
                RepoOwner = "FaserF",
                RepoName = "jellyfin-streamhub",
                Enabled = true,
                MinSeverity = LogLevel.Error,
            },
            new()
            {
                TargetKey = "__system__",
                Name = "Jellyfin System",
                AssemblyName = "Jellyfin.System",
                RepoOwner = "example",
                RepoName = "infra-repo",
                Enabled = true,
                MinSeverity = LogLevel.Error,
            },
        };

        monitor.UpdateTargets(targets, cfg);

        monitor.TryResolveTarget("Jellyfin.Plugin.StreamHub.Services.Sync", LogLevel.Error, out var pluginKey).Should().BeTrue();
        pluginKey.Should().Be("plugin:streamhub");

        monitor.TryResolveTarget("Emby.Server.Implementations.Library.LibraryManager", LogLevel.Error, out var sysKey).Should().BeTrue();
        sysKey.Should().Be("__system__");

        monitor.TryResolveTarget("Jellyfin.Plugin.IssueReporter.Services.IssueReporterCoordinator", LogLevel.Error, out _).Should().BeFalse();
    }

    [Fact]
    public void PrivacyRedactor_ShouldMaskSensitiveTokensAndIps()
    {
        var redactor = new PrivacyRedactorService();
        redactor.UpdateConfig(new PluginConfiguration { StrictEntropyGuard = true });

        var fakeToken = "ghp_" + new string('a', 36);
        var redacted = redactor.Redact($"Failed connecting to 203.0.113.50 with {fakeToken}");
        redacted.Text.Should().NotContain("203.0.113.50");
        redacted.Text.Should().NotContain(fakeToken);
    }

    [Fact]
    public void Deduplication_ShouldGroupSystemErrorsWithDifferentFilePathsIntoOneFingerprint()
    {
        var sysTarget = new PluginTarget { TargetKey = "__system__", AssemblyName = "Jellyfin.System" };
        var ev1 = new LogEvent { CategoryName = "MediaBrowser.Providers.Movies.MovieMetadataService", Message = "Error in \"Probe Provider\" for \"/data/movies/MovieA (2025)/MovieA.mp4\"", ExceptionType = "IOException" };
        var ev2 = new LogEvent { CategoryName = "MediaBrowser.Providers.Movies.MovieMetadataService", Message = "Error in \"Probe Provider\" for \"/data/movies/MovieB (2026)/MovieB.mkv\"", ExceptionType = "IOException" };

        DeduplicationService.ComputeFingerprint(sysTarget, ev1)
            .Should().Be(DeduplicationService.ComputeFingerprint(sysTarget, ev2));
    }

    [Fact]
    public void DiscoverPlugins_SystemTarget_ShouldUseAutoModeWhenDryRunFalse()
    {
        var svc = new PluginDiscoveryService();
        var cfg = new PluginConfiguration
        {
            DryRun = false,
            DefaultMode = "auto",
            EnableSystemErrorReporting = true,
            SystemErrorRepo = "FaserF/Jarvis",
            SystemErrorMinSeverity = "Error",
        };

        var targets = svc.DiscoverPlugins(System.Array.Empty<MediaBrowser.Common.Plugins.IPlugin>(), cfg);
        var sys = targets.Should().ContainSingle(t => t.TargetKey == "__system__").Subject;
        sys.Mode.Should().Be("auto");
        sys.Enabled.Should().BeTrue();
    }
}
