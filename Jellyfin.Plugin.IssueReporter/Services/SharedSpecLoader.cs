using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.IssueReporter.Services;

public sealed class SharedRedactorSpec
{
    [JsonPropertyName("sensitive_key_keywords")]
    public List<string> SensitiveKeyKeywords { get; set; } = new();

    [JsonPropertyName("safe_harvest_stopwords")]
    public List<string> SafeHarvestStopwords { get; set; } = new();

    [JsonPropertyName("scrubbers")]
    public List<SharedRegexRule> Scrubbers { get; set; } = new();
}

public sealed class SharedRegexRule
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("pattern")]
    public string Pattern { get; set; } = string.Empty;

    [JsonPropertyName("replacement")]
    public string Replacement { get; set; } = string.Empty;

    [JsonPropertyName("ignore_case")]
    public bool IgnoreCase { get; set; }
}

public sealed class SharedErrorFiltersSpec
{
    [JsonPropertyName("network")]
    public List<string> Network { get; set; } = new();

    [JsonPropertyName("auth")]
    public List<string> Auth { get; set; } = new();

    [JsonPropertyName("rate_limit")]
    public List<string> RateLimit { get; set; } = new();

    [JsonPropertyName("lifecycle")]
    public List<string> Lifecycle { get; set; } = new();
}

public sealed class SharedDedupSpec
{
    [JsonPropertyName("default_fuzzy_threshold")]
    public double DefaultFuzzyThreshold { get; set; } = 0.72;

    [JsonPropertyName("volatile_patterns")]
    public List<SharedRegexRule> VolatilePatterns { get; set; } = new();

    [JsonPropertyName("similarity_stopwords")]
    public List<string> SimilarityStopwords { get; set; } = new();
}

public sealed class SharedTemplateConventionsSpec
{
    [JsonPropertyName("max_headline_length")]
    public int MaxHeadlineLength { get; set; } = 86;

    [JsonPropertyName("title_noise_prefix_pattern")]
    public string TitleNoisePrefixPattern { get; set; } = string.Empty;

    [JsonPropertyName("redaction_disclosure")]
    public string RedactionDisclosure { get; set; } = "All credentials, tokens, hosts, and personal identifiers were redacted prior to submission.";
}

public static class SharedSpecLoader
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Lazy<SharedRedactorSpec> LazyRedactor = new(() => Load<SharedRedactorSpec>("redactor-rules.json"));
    private static readonly Lazy<SharedErrorFiltersSpec> LazyFilters = new(() => Load<SharedErrorFiltersSpec>("error-filters.json"));
    private static readonly Lazy<SharedDedupSpec> LazyDedup = new(() => Load<SharedDedupSpec>("dedup-spec.json"));
    private static readonly Lazy<SharedTemplateConventionsSpec> LazyTemplates = new(() => Load<SharedTemplateConventionsSpec>("template-conventions.json"));

    public static SharedRedactorSpec RedactorRules => LazyRedactor.Value;

    public static SharedErrorFiltersSpec ErrorFilters => LazyFilters.Value;

    public static SharedDedupSpec DedupSpec => LazyDedup.Value;

    public static SharedTemplateConventionsSpec TemplateConventions => LazyTemplates.Value;

    public static List<Regex> CompilePatterns(IEnumerable<string> patterns)
    {
        var list = new List<Regex>();
        foreach (var pat in patterns)
        {
            if (string.IsNullOrWhiteSpace(pat))
            {
                continue;
            }

            list.Add(new Regex(pat, RegexOptions.IgnoreCase | RegexOptions.Compiled));
        }

        return list;
    }

    private static T Load<T>(string fileName) where T : new()
    {
        var asm = Assembly.GetExecutingAssembly();
        var suffix = $".SharedSpecs.{fileName}";
        foreach (var name in asm.GetManifestResourceNames())
        {
            if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var stream = asm.GetManifestResourceStream(name);
            if (stream is null)
            {
                break;
            }

            return JsonSerializer.Deserialize<T>(stream, JsonOptions) ?? new T();
        }

        return new T();
    }
}
