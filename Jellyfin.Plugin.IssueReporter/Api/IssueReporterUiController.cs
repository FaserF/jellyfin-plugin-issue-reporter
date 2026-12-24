using System.IO;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.IssueReporter.Api;

/// <summary>
/// Serves modular repo-template v10 jellyfin-ui assets for Issue Reporter configuration pages.
/// </summary>
[ApiController]
[Route("IssueReporter/ui")]
public sealed class IssueReporterUiController : ControllerBase
{
    [HttpGet("{asset}")]
    [AllowAnonymous]
    public ActionResult GetUiAsset(string asset)
    {
        var contentType = asset switch
        {
            "faserf-tokens.css" => "text/css; charset=utf-8",
            "faserf-themes.css" => "text/css; charset=utf-8",
            "faserf-base.css" => "text/css; charset=utf-8",
            "ui-core.css" => "text/css; charset=utf-8",
            "faserf-jellyfin-ui.css" => "text/css; charset=utf-8",
            "ui-core.js" => "application/javascript; charset=utf-8",
            "jellyfin-ui.js" => "application/javascript; charset=utf-8",
            _ => null,
        };
        if (contentType == null)
        {
            return NotFound();
        }

        var resName = $"{typeof(Plugin).Namespace}.Configuration.ui.{asset}";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resName);
        if (stream == null)
        {
            return NotFound();
        }

        using var reader = new StreamReader(stream);
        return Content(reader.ReadToEnd(), contentType);
    }
}
