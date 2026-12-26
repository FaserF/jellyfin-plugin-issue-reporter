using System;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.IssueReporter.Configuration;
using Jellyfin.Plugin.IssueReporter.Models;

namespace Jellyfin.Plugin.IssueReporter.Services;

public sealed partial class IssueReporterCoordinator
{
    public async Task FlushRetryQueueAsync(PluginConfiguration config, CancellationToken ct = default)
    {
        foreach (var item in _store.GetDueRetries(3))
        {
            if (_store.IsDismissedOrCooldown(item.Fingerprint, config.CooldownHours))
            {
                _store.RemoveRetry(item.Fingerprint);
                continue;
            }

            if (!_store.WithinRateLimits(item.Repo, config) || !_store.IsSubmissionSpaced())
            {
                break;
            }

            var (safe, _) = _redactor.VerifyNoLeaks(item.Title, item.Body);
            if (!safe)
            {
                _store.Stats.LeakGuardBlocks++;
                _store.RemoveRetry(item.Fingerprint);
                continue;
            }

            var parts = item.Repo.Split('/', 2);
            if (parts.Length != 2)
            {
                _store.RemoveRetry(item.Fingerprint);
                continue;
            }

            try
            {
                if (item.Kind == "comment" && item.IssueNumber is not null)
                {
                    await _github.CreateCommentAsync(config, parts[0], parts[1], item.IssueNumber.Value, item.Body, ct);
                    _store.Stats.CommentsPosted++;
                }
                else
                {
                    var (_, url) = await _github.CreateIssueAsync(config, parts[0], parts[1], item.Title, item.Body, item.Labels, ct);
                    _store.Stats.IssuesCreated++;
                    _store.Stats.LastIssueUrl = url;
                }

                _store.SetCooldown(item.Fingerprint);
                _store.RecordPostRate(item.Repo);
                _store.RemoveRetry(item.Fingerprint);
            }
            catch (GitHubApiException ex) when (ex is GitHubRateLimitException or GitHubNetworkException)
            {
                _store.EnqueueRetry(item.Kind, item.TargetKey, item.Repo, item.Fingerprint, item.Title, item.Body, item.Labels, item.IssueNumber, ex.Message, (ex as GitHubRateLimitException)?.ResetAt);
                break;
            }
            catch (GitHubApiException)
            {
                _store.RemoveRetry(item.Fingerprint);
            }
        }
    }

    public async Task<string> ApproveDraftAsync(string draftId, CancellationToken ct = default)
    {
        var draft = _store.GetDraft(draftId) ?? throw new InvalidOperationException($"Unknown draft {draftId}");
        var (safe, reasons) = _redactor.VerifyNoLeaks(draft.Title, draft.Body);
        if (!safe)
        {
            _store.Stats.LeakGuardBlocks++;
            throw new InvalidOperationException($"Leak Guard aborted draft {draftId}: {string.Join(", ", reasons)}");
        }

        var parts = draft.Repo.Split('/', 2);
        var (_, url) = await _github.CreateIssueAsync(CurrentConfig, parts[0], parts[1], draft.Title, draft.Body, draft.Labels, ct);
        _store.PopDraft(draftId);
        _store.Stats.IssuesCreated++;
        _store.Stats.LastIssueUrl = url;
        _store.SetCooldown(draft.Fingerprint);
        _store.RecordPostRate(draft.Repo);
        _store.Save();
        return url;
    }

    public async Task<object> PreviewDraftAsync(string targetKey, string sampleMessage, string severity, CancellationToken ct = default)
    {
        if (!_targets.TryGetValue(targetKey, out var target))
        {
            throw new InvalidOperationException($"Unknown target {targetKey}");
        }

        var red = _redactor.Redact(sampleMessage);
        var lvl = PluginDiscoveryService.ParseLogLevel(severity);
        var ev = new LogEvent { TargetKey = targetKey, CategoryName = target.AssemblyName, Level = lvl, Severity = severity.ToUpperInvariant(), Message = red.Text };
        var fp = DeduplicationService.ComputeFingerprint(target, ev);
        var rendered = await _templateEngine.RenderIssueAsync(CurrentConfig, target, ev, red.Text, string.Empty, fp, 1, _appHost.ApplicationVersionString, null, ct);
        var (passed, reasons) = _redactor.VerifyNoLeaks(rendered.Title, rendered.Body);
        return new
        {
            repo = rendered.Repo,
            title = rendered.Title,
            body = rendered.Body,
            template_used = rendered.TemplateUsed,
            leak_guard_passed = passed,
            leak_guard_reasons = reasons,
        };
    }
}
