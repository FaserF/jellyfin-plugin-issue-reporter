using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Jellyfin.Plugin.IssueReporter.Services;

public sealed partial class GitHubApiClient
{
    private void UpdateRateLimits(HttpResponseHeaders headers)
    {
        var resource = headers.TryGetValues("X-RateLimit-Resource", out var resVals)
            ? (resVals.FirstOrDefault() ?? "core").ToLowerInvariant()
            : "core";
        if (headers.TryGetValues("X-RateLimit-Remaining", out var remVals) && int.TryParse(remVals.FirstOrDefault(), out var rem))
        {
            if (resource == "search")
            {
                _searchRemaining = rem;
            }
            else
            {
                _coreRemaining = rem;
            }
        }

        if (headers.TryGetValues("X-RateLimit-Reset", out var rstVals) && long.TryParse(rstVals.FirstOrDefault(), out var rst))
        {
            if (resource == "search")
            {
                _searchResetEpoch = rst;
            }
            else
            {
                _coreResetEpoch = rst;
            }
        }
    }

    private void ThrowIfErrorStatus(HttpResponseMessage resp, string text, string resource)
    {
        var code = (int)resp.StatusCode;
        if (code < 400)
        {
            return;
        }

        if (code == 429 || (code == 403 && ((resource == "search" && _searchRemaining == 0) || (resource == "core" && _coreRemaining == 0) || resp.Headers.Contains("Retry-After"))))
        {
            var rstEpoch = resource == "search" ? _searchResetEpoch : _coreResetEpoch;
            var resetAt = rstEpoch is not null ? DateTimeOffset.FromUnixTimeSeconds(rstEpoch.Value) : DateTimeOffset.UtcNow.AddMinutes(5);
            throw new GitHubRateLimitException($"GitHub rate limit exhausted ({code}).", resetAt);
        }

        if (code >= 500)
        {
            RecordFailure();
            throw new GitHubNetworkException($"GitHub server error ({code}): {text[..Math.Min(200, text.Length)]}");
        }

        throw new GitHubApiException($"GitHub API error ({code}): {text[..Math.Min(200, text.Length)]}", code);
    }

    private void RecordSuccess()
    {
        _consecutiveFailures = 0;
        _circuitOpenUntil = null;
    }

    private void RecordFailure()
    {
        _consecutiveFailures++;
        if (_consecutiveFailures >= 3)
        {
            _circuitOpenUntil = DateTimeOffset.UtcNow.AddMinutes(5);
        }
    }

    private static GitHubIssueRecord ParseIssue(JsonElement item)
    {
        DateTimeOffset? closedAt = null;
        if (item.TryGetProperty("closed_at", out var c) && DateTimeOffset.TryParse(c.GetString(), out var dt))
        {
            closedAt = dt;
        }

        return new GitHubIssueRecord
        {
            Number = item.GetProperty("number").GetInt32(),
            HtmlUrl = item.TryGetProperty("html_url", out var u) ? (u.GetString() ?? string.Empty) : string.Empty,
            State = item.TryGetProperty("state", out var s) ? (s.GetString() ?? "open") : "open",
            Title = item.TryGetProperty("title", out var t) ? (t.GetString() ?? string.Empty) : string.Empty,
            Body = item.TryGetProperty("body", out var b) ? (b.GetString() ?? string.Empty) : string.Empty,
            ClosedAt = closedAt,
        };
    }
}
