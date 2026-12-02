using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.Services;
using Varmelast.Umbraco.Services;

// The heat-data API the Angular app calls (VU-60). Four routes, matching the app's own paths

namespace Varmelast.Umbraco.Controllers;

// The heat-data API the Angular app calls (VU-60). Four routes, matching the app's own paths
// exactly - the app is not ours to change, so its contract is fixed and this controller conforms
// to it:
//
//   /api/v1/heatdata                    live readings + map objects + legend
//   /api/v1/heatdata/dictionary         every string the app displays
//   /api/v1/heatdata/historical         the prognosis chart's series
//   /api/v1/heatdata/revisionplan       the revision-plan calendar
//
// Each response mixes two kinds of data:
//   LIVE      - sensor readings, timestamps, directions. These belong to the upstream API
//               (Varmelast.HeatData.Api) and are fetched from it.
//   EDITOR    - map objects and the value mappings. These are Umbraco content, and are the reason
//               this controller exists: VU-61 and VU-62 make them editable.
//
// The editor-owned half is empty until those stories land, and the endpoints are built so that is
// a valid state rather than a broken one: an empty collection returns the key with an empty array,
// which is what the app already handles for a half-filled section.
//
// Route names differ from the upstream's in one place, and the reasoning is the whole point of the
// proxy: the app calls /api/v1/heatdata/historical while the upstream serves
// api/v1/historicalHeatData. Translating here keeps the app's contract stable while the upstream
// stays free to name its own routes.
[ApiController]
public class HeatDataController : ControllerBase
{
    private readonly HeatDataUpstream _upstream;
    private readonly IContentService _contentService;
    private readonly IContentTypeService _contentTypeService;
    private readonly ILogger<HeatDataController> _logger;

    public HeatDataController(
        HeatDataUpstream upstream,
        IContentService contentService,
        IContentTypeService contentTypeService,
        ILogger<HeatDataController> logger)
    {
        _upstream = upstream;
        _contentService = contentService;
        _contentTypeService = contentTypeService;
        _logger = logger;
    }

    // GET /api/v1/heatdata?contextSite=varmelast_dk
    [HttpGet("/api/v1/heatdata")]
    public async Task<IActionResult> GetHeatData(string? contextSite, CancellationToken cancellationToken)
    {
        (string baseUrl, _) = GetSettings();
        JsonElement? live = await _upstream.GetAsync(baseUrl, "api/v1/heatData", Query(contextSite), cancellationToken);

        // The live body carries objects[] and legend[] from the upstream, but those are exactly the
        // two fields that belong to us now. They are dropped and re-supplied from content, so the
        // response is assembled rather than proxied - which is what lets Umbraco become their home
        // without the app noticing.
        var body = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["timestamp"] = Live(live, "timestamp"),
            ["accDirection"] = Live(live, "accDirection"),
            ["heatDirection"] = Live(live, "heatDirection"),
            ["vfToCtr"] = Live(live, "vfToCtr"),
            ["vfToVeks"] = Live(live, "vfToVeks"),
            ["data"] = Live(live, "data") ?? new List<object>(),
            ["objects"] = MapObjects(),
            ["legend"] = ValueMappings(),
        };

        return Ok(body);
    }

    // GET /api/v1/heatdata/dictionary?contextSite=varmelast_dk
    [HttpGet("/api/v1/heatdata/dictionary")]
    public async Task<IActionResult> GetDictionary(string? contextSite, CancellationToken cancellationToken)
    {
        (string baseUrl, _) = GetSettings();
        JsonElement? upstream = await _upstream.GetAsync(baseUrl, "api/v1/heatdata/dictionary", Query(contextSite), cancellationToken);

        // VU-63 replaces the upstream's dictionary with translations from Umbraco. Until it lands
        // the upstream still owns every string, so this is a pass-through - and the shape it
        // returns is the shape that story has to reproduce.
        return Ok(upstream is null ? EmptyDictionary() : upstream.Value.Clone());
    }

    // GET /api/v1/heatdata/historical?from&to&intervalMinutes&contextSite
    //
    // The app's path, not the upstream's: the upstream serves api/v1/historicalHeatData.
    [HttpGet("/api/v1/heatdata/historical")]
    public async Task<IActionResult> GetHistorical(
        string? from, string? to, int? intervalMinutes, string? contextSite, CancellationToken cancellationToken)
    {
        (string baseUrl, _) = GetSettings();

        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(from)) query.Add("from=" + Uri.EscapeDataString(from));
        if (!string.IsNullOrWhiteSpace(to)) query.Add("to=" + Uri.EscapeDataString(to));
        if (intervalMinutes.HasValue) query.Add("intervalMinutes=" + intervalMinutes.Value);
        if (!string.IsNullOrWhiteSpace(contextSite)) query.Add("contextSite=" + Uri.EscapeDataString(contextSite));

        // The translated upstream route.
        JsonElement? upstream = await _upstream.GetAsync(baseUrl, "api/v1/historicalHeatData", string.Join("&", query), cancellationToken);

        // legend[] is ours; from/times are the upstream's. Same split as the live endpoint.
        var body = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["from"] = Live(upstream, "from"),
            ["to"] = Live(upstream, "to"),
            ["interval"] = Live(upstream, "interval"),
            ["legend"] = ValueMappings(),
            ["times"] = Live(upstream, "times") ?? new List<object>(),
        };

        return Ok(body);
    }

    // GET /api/v1/heatdata/revisionplan
    //
    // No contextSite on this one - the app does not send it here, and neither does the upstream
    // care about it. Pure pass-through: every field is the upstream's.
    [HttpGet("/api/v1/heatdata/revisionplan")]
    public async Task<IActionResult> GetRevisionPlan(CancellationToken cancellationToken)
    {
        (string baseUrl, _) = GetSettings();
        JsonElement? upstream = await _upstream.GetAsync(baseUrl, "api/v1/revisionplan", query: null, cancellationToken);

        return Ok(upstream is null ? Array.Empty<object>() : upstream.Value.Clone());
    }

    // ---- the editor-owned half ------------------------------------------------

    // Map objects and value mappings live under the heat-data settings container. They are empty in
    // this story - VU-61 adds the map objects, VU-62 the value mappings - so these read the two
    // child types and return an empty list when there is nothing to read. Both are written against
    // the child aliases those stories will create, so the wiring is in place before the content is.
    private List<Dictionary<string, object?>> MapObjects()
    {
        var objects = new List<Dictionary<string, object?>>();
        IContent? settings = HeatDataSettings();
        if (settings is null)
        {
            return objects;
        }

        foreach (IContent plant in GetChildren(settings)
            .Where(c => c.ContentType.Alias == "varmelastHeatDataPlant"))
        {
            objects.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["key"] = plant.GetValue<string>("key"),
                ["title"] = plant.GetValue<string>("title"),
                ["text"] = plant.GetValue<string>("text"),
                ["link"] = plant.GetValue<object>("link"),
                ["posX"] = plant.GetValue<string>("posX"),
                ["posY"] = plant.GetValue<string>("posY"),
                ["backgroundColor"] = plant.GetValue<string>("backgroundColor"),
                ["borderColor"] = plant.GetValue<string>("borderColor"),
                ["type"] = plant.GetValue<string>("type"),
                ["showOnGraph"] = plant.GetValue<bool>("showOnGraph"),
                ["showOnGraphLegend"] = plant.GetValue<bool>("showOnGraphLegend"),
            });
        }

        return objects;
    }

    private List<Dictionary<string, object?>> ValueMappings()
    {
        var mappings = new List<Dictionary<string, object?>>();
        IContent? settings = HeatDataSettings();
        if (settings is null)
        {
            return mappings;
        }

        foreach (IContent mapping in GetChildren(settings)
            .Where(c => c.ContentType.Alias == "varmelastHeatDataValueMapping"))
        {
            mappings.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["key"] = mapping.GetValue<string>("key"),
                ["title"] = mapping.GetValue<string>("title"),
                ["units"] = mapping.GetValue<string>("units"),
                ["sortOrder"] = mapping.GetValue<int>("sortOrder"),
                ["backgroundColor"] = mapping.GetValue<string>("backgroundColor"),
                ["borderColor"] = mapping.GetValue<string>("borderColor"),
                ["showOnGraph"] = mapping.GetValue<bool>("showOnGraph"),
                ["showOnGraphLegend"] = mapping.GetValue<bool>("showOnGraphLegend"),
            });
        }

        return mappings;
    }

    // ---- plumbing -------------------------------------------------------------

    // The heat-data settings container, if an editor has created one. Not an error when absent: the
    // endpoints are correct with empty collections, and a site that has not set the container up
    // yet must still serve a valid body.
    private IContent? HeatDataSettings()
    {
        // IContentService rather than the published-content cache: this controller is server-side
        // code outside a view, and IContentService is the pattern the rest of this project uses
        // there (SiteStructureBootstrapper reads settings and children the same way). Reading the
        // draft rather than the published copy also means an editor sees the effect of a save
        // here immediately, which is what a settings endpoint should do.
        IContentType? type = _contentTypeService.Get(HeatDataSettingsAliasConstant);
        if (type is null)
        {
            return null;
        }

        return _contentService.GetPagedOfType(type.Id, 0, 10, out _, null!, null)
            .FirstOrDefault(c => !c.Trashed);
    }

    // Kept as a literal rather than a shared const so this file has no dependency on the
    // bootstrapper's constants, which are private.
    private const string HeatDataSettingsAliasConstant = "varmelastHeatDataSettings";

    // Children of the settings container, in tree order, trashed ones excluded.
    private List<IContent> GetChildren(IContent parent) =>
        _contentService.GetPagedChildren(parent.Id, 0, 500, out _)
            .Where(c => !c.Trashed)
            .ToList();

    // The upstream base URL and context-site key. Both live on siteRoot's Site Settings tab, where
    // VU-59 put them because the component reads the same two values - one setting, one place.
    private (string BaseUrl, string ContextSite) GetSettings()
    {
        IContent? siteRoot = _contentService.GetRootContent()
            .FirstOrDefault(c => c.ContentType.Alias == "siteRoot");

        string baseUrl = siteRoot?.GetValue<string>("heatDataApiHost") ?? string.Empty;

        // The live value as the fallback, so an install whose settings predate this still talks to
        // the same API the live site does rather than to a relative URL that cannot resolve.
        string contextSite = siteRoot?.GetValue<string>("heatDataApiContextSite") ?? "varmelast_dk";
        if (string.IsNullOrWhiteSpace(contextSite))
        {
            contextSite = "varmelast_dk";
        }

        return (baseUrl, contextSite);
    }

    // The contextSite parameter the app always sends, defaulted from settings.
    private static string? Query(string? contextSite) =>
        string.IsNullOrWhiteSpace(contextSite) ? null : "contextSite=" + Uri.EscapeDataString(contextSite);

    // One field from the upstream's body, or null when there is no body. Used as-is rather than
    // re-typed: the field's JSON type is the upstream's business, and the contract is that this
    // controller reproduces it.
    private static object? Live(JsonElement? live, string name)
    {
        if (live is null || live.Value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return live.Value.TryGetProperty(name, out JsonElement value) ? value.Clone() : null;
    }

    // The dictionary's shape when the upstream cannot be reached. VU-63 fills it from translations;
    // until then an object with the seven group keys present and empty is a valid, non-crashing
    // body - the app reads dictionary.legend.linesTitle and friends, and an empty string renders as
    // nothing rather than throwing.
    private static Dictionary<string, object?> EmptyDictionary() => new(StringComparer.Ordinal)
    {
        ["header"] = EmptyGroup("view", "mapView", "historicalDataView", "info", "infoText"),
        ["mobileHeader"] = EmptyGroup("info", "infoText"),
        ["legend"] = EmptyGroup("plantTitle", "linesTitle", "infoPanelLinkTitle", "infoPanelTitle", "infoPanelText", "infoPanelShortText", "dataUpdatedPrefix", "consumption"),
        ["production"] = EmptyGroup("title", "total", "explanation"),
        ["localProduction"] = EmptyGroup("title"),
        ["accumulator"] = EmptyGroup("title", "increasing", "decreasing"),
        ["datePicker"] = EmptyGroup("title", "selectDate", "from", "to"),
    };

    private static Dictionary<string, object?> EmptyGroup(params string[] keys) =>
        keys.ToDictionary(k => k, _ => (object?)string.Empty, StringComparer.Ordinal);
}