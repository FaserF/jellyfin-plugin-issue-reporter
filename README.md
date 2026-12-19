<!-- readme:header-start -->
<!-- ha-marketplace:exclude-start -->
<p align="center">
  <img src="https://capsule-render.vercel.app/api?type=waving&color=aa5cc3&height=200&section=header&text=jellyfin-plugin-issue-reporter&fontSize=44&fontColor=ffffff&fontAlignY=40&desc=Resource-efficient%20Jellyfin%20plugin%20that%20monitors%20plugin%20logs%2C%20masks%20sensitive%20data%20acro...&descAlignY=68&descSize=18" alt="jellyfin-plugin-issue-reporter Banner" width="100%">
</p>
<!-- ha-marketplace:exclude-end -->

# jellyfin-plugin-issue-reporter

<!-- ha-marketplace:exclude-start -->
[![CI](https://github.com/FaserF/jellyfin-plugin-issue-reporter/actions/workflows/ci.yml/badge.svg)](https://github.com/FaserF/jellyfin-plugin-issue-reporter/actions/workflows/ci.yml)
[![GitHub Release](https://img.shields.io/github/v/release/FaserF/jellyfin-plugin-issue-reporter?style=flat-square)](https://github.com/FaserF/jellyfin-plugin-issue-reporter/releases)
[![License](https://img.shields.io/github/license/FaserF/jellyfin-plugin-issue-reporter.svg?style=flat-square)](LICENSE)
[![Hermes Agent](https://img.shields.io/badge/managed_by-Hermes_Fleet_AI-blue.svg)](https://github.com/apps/faserf-hermes-agent)
[![Documentation](https://img.shields.io/badge/docs-Astro_Starlight-blue.svg?style=flat-square)](https://faserf.github.io/jellyfin-plugin-issue-reporter/)
<!-- ha-marketplace:exclude-end -->

Resource-efficient Jellyfin plugin that monitors plugin logs, masks sensitive data across 4 layers, deduplicates GitHub issues, and auto-fills issue templates.

## 🧭 Quick Links

| | | | |
| :--- | :--- | :--- | :--- |
| [📖 Docs](https://faserf.github.io/jellyfin-plugin-issue-reporter/) | [✨ Features](#-features) | [📦 Installation](#-installation) | [🐛 Issues](https://github.com/FaserF/jellyfin-plugin-issue-reporter/issues) |
| [🛡️ Security](SECURITY.md) | [🤝 Contributing](#-contributing) | [❤️ Support](#-support-this-project) | [📄 License](#-license) |
<!-- readme:header-end -->

<!-- readme:docs-start -->
## 📖 Documentation & Guides

> Browse the interactive documentation UI at **[https://faserf.github.io/jellyfin-plugin-issue-reporter/](https://faserf.github.io/jellyfin-plugin-issue-reporter/)** — featuring full-text search, dark/light mode, configuration guides, and FAQ.

[🛡️ Security](https://faserf.github.io/jellyfin-plugin-issue-reporter/security/)
<!-- readme:docs-end -->

<!-- readme:custom-start -->
A **resource-efficient Jellyfin plugin** that monitors installed plugin logs via an O(1) `ILoggerProvider` + bounded async `Channel<LogEvent>`, filters out local/transient errors, masks secrets & PII across 4 security layers, deduplicates GitHub issues with ETag caching & version intelligence, and auto-fills target repositories' `.github/ISSUE_TEMPLATE` forms.

> [!NOTE]
> **Target Audience — Jellyfin Plugin Developers:**
> This plugin is primarily designed for **Jellyfin plugin developers and maintainers** monitoring their own plugins, `-dev`/`beta` builds, and staging servers. Automated submission should be restricted to repositories you maintain or actively test.

---

## Features

- **Resource-Efficient O(1) Log Monitoring (`ResourceEfficientLogMonitor`)**
  - Hooks directly into Jellyfin's `ILoggerFactory` via `ILoggerProvider` — zero log-file polling or disk tailing.
  - O(1) severity & category prefix filtering on the hot path, pushing into a bounded `Channel<LogEvent>(250, DropOldest)` drained asynchronously by a `BackgroundService` with 2-second burst coalescing.
  - Out-of-the-box **self-monitoring** for `Jellyfin.Plugin.IssueReporter` protected by `AsyncLocal<bool>` re-entrancy & loop-breaker guards.
- **Dynamic Plugin Discovery & Universal Repo Mapping**
  - Discovers installed plugins via `IPluginManager`, `meta.json` (`owner`, `sourceUrl`), and assembly `RepositoryUrl` metadata.
  - Built-in support for `FaserF` Jellyfin plugins (`youtube-jellyfin`, `emby-jellyfin`, `crunchyroll-jellyfin`, `animekai-jellyfin`, `jellyfin-ai-companion`, `jellyfin-plugin-MediathekViewDL`, `jellyfin-plugin-ai-search`, `jellyfin-plugin-ratings`, `jellyfin-plugin-issue-reporter`) plus **universal custom mappings** (`PluginNameOrAssembly=owner/repo`) and owner allowlist filtering (`self`, `custom`, `manual`).
- **4-Layer Zero-Leak Privacy & Redaction Pipeline**
  1. **Dynamic Config Harvester:** Extracts secrets from Jellyfin plugin XML configuration files (`*Token*`, `*Secret*`, `*Key*`, `*Password*`, `*Cookie*`, etc.).
  2. **Built-in Compiled Regex Scrubbers:** Masks GitHub/JWT/Bearer/API tokens, PEM keys, URL credentials, IPv4, MAC, Tailnet/local domains, emails, UUIDs, and OS user paths.
  3. **Custom User Rules:** Add custom domains/words and regexes.
  4. **Fail-Closed Pre-Flight Leak Guard:** Scans every rendered issue title & body (including Shannon entropy checks) and aborts if any secret survives.
- **GitHub API Efficiency, Anti-Spam & Persistent Retry Outbox**
  - **ETag (`If-None-Match` / `304 Not Modified`)** caching for repo issues, releases, templates, and comments, plus stale-on-error fallback.
  - Local ETag-cached issue index avoids GitHub's `30 req/min` Search API limit.
  - Proactive `core`/`search` rate-limit reserve checks, 3-failure circuit breaker, 30s write spacing, hourly/daily/per-repo caps, and a 60m per-target flood breaker.
  - Persistent `state.json` retry outbox (`QueuedSubmission`) with exponential backoff (`2m -> 10m -> 30m -> 2h -> 6h`) on network or rate-limit errors.

---

## Installation

1. In Jellyfin Dashboard -> **Plugins** -> **Repositories** -> **Add**, add:
   `https://raw.githubusercontent.com/FaserF/jellyfin-plugin-issue-reporter/main/manifest.json`
2. Install **Issue Reporter** from the Catalog and restart Jellyfin.
3. Open **Dashboard -> Plugins -> Issue Reporter** to configure authentication (GitHub App PEM, OAuth Device Flow, or PAT) and owner filtering.

## License

Distributed under the [MIT License](LICENSE).
<!-- readme:custom-end -->

<!-- readme:install-start -->
## 📦 Installation

1. Open your **Jellyfin Dashboard → Plugins → Repositories**.
2. Add the plugin repository or download the latest release from [GitHub Releases](https://github.com/FaserF/jellyfin-plugin-issue-reporter/releases).
3. Install the plugin from the catalog and restart Jellyfin.
<!-- readme:install-end -->

<!-- readme:support-start -->
## ❤️ Support This Project

> I maintain this project in my **free time** — bug hunting, new features, and testing on real hardware. Every donation helps keep open-source projects independent and 100% free.

<div align="center">

[![GitHub Sponsors](https://img.shields.io/badge/Sponsor%20on-GitHub-%23EA4AAA?style=for-the-badge&logo=github-sponsors&logoColor=white)](https://github.com/sponsors/FaserF)&nbsp;&nbsp;
[![PayPal](https://img.shields.io/badge/Donate%20via-PayPal-%2300457C?style=for-the-badge&logo=paypal&logoColor=white)](https://paypal.me/FaserF)

</div>

More sponsorship options: [https://fabiseitz.de/sponsor.html](https://fabiseitz.de/sponsor.html)
<!-- readme:support-end -->

<!-- readme:footer-start -->
## 🤖 Autonomous Agent Commands

Interact with `faserf-hermes-agent[bot]` in issues and pull requests:

- `@faserf-hermes-agent review` — Request an on-demand automated code review.
- `@faserf-hermes-agent resolve` — Request autonomous investigation and bugfix PR generation.
- `@faserf-hermes-agent help` — Display supported commands and capabilities.

## 🤝 Contributing

Contributions, issues, and feature requests are welcome via the [issues page](https://github.com/FaserF/jellyfin-plugin-issue-reporter/issues).

## 📄 License

Distributed under the [MIT License](LICENSE).
<!-- readme:footer-end -->
