using System;
using System.IO;
using FluentAssertions;
using Jellyfin.Plugin.IssueReporter.Configuration;
using Jellyfin.Plugin.IssueReporter.Models;
using Jellyfin.Plugin.IssueReporter.Services;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Jellyfin.Plugin.IssueReporter.Tests;

public sealed class PrivacyAndFilterTests
{
    [Fact]
    public void Redactor_MasksAllFourLayers_AndLeakGuardCatchesSurvivingSecrets()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"jf_ir_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, "OtherPlugin.xml"),
                "<PluginConfig><ApiSecret>SuperSecretPluginValue99</ApiSecret><GitHubUser>FaserF</GitHubUser></PluginConfig>");

            var cfg = new PluginConfiguration
            {
                GitHubUser = "FaserF",
                CustomRedactions = "myhome.example",
                CustomRedactionRegexes = @"ACCT-\d{4}",
                StrictEntropyGuard = true,
            };

            var redactor = new PrivacyRedactorService();
            redactor.UpdateConfig(cfg);
            var count = redactor.RefreshSecretsFromDirectory(tempDir);
            count.Should().Be(1);

            var raw = "Error calling https://user:pass@myhome.example/api with ghp_1234567890abcdefghij123456, SuperSecretPluginValue99, ACCT-4242, 192.168.1.50, admin@myhome.example, and FaserF/youtube-jellyfin";
            var res = redactor.Redact(raw);

            res.Text.Should().NotContain("SuperSecretPluginValue99");
            res.Text.Should().NotContain("myhome.example");
            res.Text.Should().NotContain("ghp_1234567890abcdefghij123456");
            res.Text.Should().NotContain("ACCT-4242");
            res.Text.Should().NotContain("192.168.1.50");
            res.Text.Should().Contain("FaserF/youtube-jellyfin");

            var (passed, _) = redactor.VerifyNoLeaks("Title", res.Text);
            passed.Should().BeTrue();

            var (failPassed, reasons) = redactor.VerifyNoLeaks("Title", "Leaked SuperSecretPluginValue99");
            failPassed.Should().BeFalse();
            reasons.Should().Contain("harvested_secret_survived");
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Fact]
    public void ErrorFilter_IgnoresLocalTransientErrors_AndRespectsCustomPatterns()
    {
        var cfg = new PluginConfiguration
        {
            IgnoreNetworkErrors = true,
            IgnoreAuthErrors = true,
            IgnoreRateLimitErrors = true,
            IgnoreLifecycleErrors = true,
            CustomIgnorePatterns = @"expected_local_noise_\d+",
        };

        var filter = new ErrorFilterService();
        filter.UpdateConfig(cfg);

        filter.ShouldIgnore(new LogEvent { ExceptionType = "SocketException", Message = "Connection refused" }, cfg).Ignore.Should().BeTrue();
        filter.ShouldIgnore(new LogEvent { Message = "401 Unauthorized from upstream" }, cfg).Ignore.Should().BeTrue();
        filter.ShouldIgnore(new LogEvent { Message = "429 Too Many Requests" }, cfg).Ignore.Should().BeTrue();
        filter.ShouldIgnore(new LogEvent { ExceptionType = "OperationCanceledException", Message = "host is shutting down" }, cfg).Ignore.Should().BeTrue();
        filter.ShouldIgnore(new LogEvent { Message = "Hit expected_local_noise_12" }, cfg).Ignore.Should().BeTrue();

        var genuine = filter.ShouldIgnore(new LogEvent { ExceptionType = "NullReferenceException", Message = "Object reference not set" }, cfg);
        genuine.Ignore.Should().BeFalse();
    }

    [Fact]
    public void SharedSpecLoader_LoadsEmbeddedSpecs()
    {
        SharedSpecLoader.RedactorRules.SensitiveKeyKeywords.Should().NotBeEmpty();
        SharedSpecLoader.RedactorRules.Scrubbers.Should().NotBeEmpty();
        SharedSpecLoader.ErrorFilters.Network.Should().NotBeEmpty();
        SharedSpecLoader.DedupSpec.VolatilePatterns.Should().NotBeEmpty();
        SharedSpecLoader.TemplateConventions.MaxHeadlineLength.Should().BeGreaterThan(0);
    }

    [Fact]
    public void ErrorFilter_FiltersExternalMetadataNotFoundAndStrmProbeByDefault()
    {
        var cfg = new PluginConfiguration();
        var filter = new ErrorFilterService();
        filter.UpdateConfig(cfg);

        var tvdb = filter.ShouldIgnore(new LogEvent
        {
            CategoryName = "Jellyfin.Plugin.Tvdb.Providers.TvdbEpisodeImageProvider",
            Message = "Episode 0x82 not found for series 371572:\"House of the Dragon\"",
        }, cfg);
        tvdb.Ignore.Should().BeTrue();
        tvdb.Reason.Should().Be("external_metadata_not_found");

        var strm = filter.ShouldIgnore(new LogEvent
        {
            ExceptionType = "MediaBrowser.Common.FfmpegException",
            Message = "Error in \"Probe Provider\" for \"/data/animekai/movies/movie.strm\"",
        }, cfg);
        strm.Ignore.Should().BeTrue();
        strm.Reason.Should().Be("strm_probe_error");

        cfg.IgnoreExternalMetadataNotFound = false;
        cfg.IgnoreStrmProbeErrors = false;
        filter.ShouldIgnore(new LogEvent { CategoryName = "TheTVDB", Message = "Series not found" }, cfg).Ignore.Should().BeFalse();
        filter.ShouldIgnore(new LogEvent { Message = "Error in \"Probe Provider\" for \"/data/tv/ep.strm\"" }, cfg).Ignore.Should().BeFalse();
    }

    [Fact]
    public void ErrorFilter_FiltersHttpClientTimeoutAndLocalMediaNoiseByDefault()
    {
        var cfg = new PluginConfiguration();
        var filter = new ErrorFilterService();
        filter.UpdateConfig(cfg);

        filter.ShouldIgnore(new LogEvent { Message = "Error processing request: \"The request was canceled due to the configured HttpClient.Timeout of 100 seconds elapsing.\"" }, cfg)
            .Should().Be((true, "network_error"));

        filter.ShouldIgnore(new LogEvent { Message = "Error processing request: \"Could not find file '/data/tv/Show (2026)/backdrop.jpg'\"" }, cfg)
            .Should().Be((true, "local_media_noise"));

        filter.ShouldIgnore(new LogEvent { ExceptionType = "MediaBrowser.Common.FfmpegException", Message = "ffprobe failed - streams and format are both null." }, cfg)
            .Should().Be((true, "local_media_noise"));

        filter.ShouldIgnore(new LogEvent { ExceptionType = "MediaBrowser.Common.FfmpegException", Message = "Error extracting chapter images for \"/data/tv/ep.mkv\"" }, cfg)
            .Should().Be((true, "local_media_noise"));

        filter.ShouldIgnore(new LogEvent { ExceptionType = "System.Xml.XmlException", Message = "Error reading existing nfo" }, cfg)
            .Should().Be((true, "local_media_noise"));

        cfg.IgnoreLocalMediaNoise = false;
        filter.ShouldIgnore(new LogEvent { ExceptionType = "System.Xml.XmlException", Message = "Error reading existing nfo" }, cfg).Ignore.Should().BeFalse();
    }

    [Fact]
    public void Deduplication_NormalizesPathsAndVolatileTokensForPlugins()
    {
        var target = new PluginTarget { TargetKey = "plugin:test", AssemblyName = "Test.Plugin" };
        var ev1 = new LogEvent { CategoryName = "Cat", ExceptionType = "IOException", Message = "Failed at 2026-12-16T10:00:00Z on 192.0.2.10 for \"/data/tv/ShowA.mkv\"" };
        var ev2 = new LogEvent { CategoryName = "Cat", ExceptionType = "IOException", Message = "Failed at 2026-12-16T11:22:33Z on 198.51.100.5 for \"/data/tv/ShowB.mkv\"" };

        DeduplicationService.ComputeFingerprint(target, ev1).Should().Be(DeduplicationService.ComputeFingerprint(target, ev2));
    }
}
