using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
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
//   /api/v1/heatdata/historical         the historical chart's series
//   /api/v1/heatdata/prognosis          the prognosis chart's series (the lasso API, VU-65)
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
    private readonly IConfiguration _configuration;
    private readonly ILogger<HeatDataController> _logger;

    public HeatDataController(
        HeatDataUpstream upstream,
        IContentService contentService,
        IContentTypeService contentTypeService,
        IConfiguration configuration,
        ILogger<HeatDataController> logger)
    {
        _upstream = upstream;
        _contentService = contentService;
        _contentTypeService = contentTypeService;
        _configuration = configuration;
        _logger = logger;
    }

    // GET /api/v1/heatdata?contextSite=varmelast_dk
    [HttpGet("/api/v1/heatdata")]
    public async Task<IActionResult> GetHeatData(string? contextSite, CancellationToken cancellationToken)
    {
        (string baseUrl, _) = GetSettings();
        JsonElement? live = await _upstream.GetAsync(baseUrl, new[] { "api/v1/heatData" }, Query(contextSite), cancellationToken);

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
        // Editor-owned from Umbraco (VU-63), so there is nothing to ask the upstream for: every
        // string the app displays comes out of the dictionary node, and a change there shows in the
        // app on the next request without a redeploy.
        //
        // The groups and keys are written out rather than reflected off the content type on purpose:
        // the app reads them by name, so the response's shape is this method's contract, and being
        // explicit about it is what keeps a new property from adding a key the app does not expect.
        Dictionary<string, object?>? dictionary = BuildDictionary();

        return Ok(dictionary ?? EmptyDictionary());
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

        // The translated upstream route, then the live origin's own spelling of it. See HeatDataUpstream.
        JsonElement? upstream = await _upstream.GetAsync(
            baseUrl, new[] { "api/v1/historicalHeatData", "api/v1/heatdata/historical" }, string.Join("&", query), cancellationToken);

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

    // GET /api/v1/heatdata/prognosis?startTime&endTime
    //
    // The prognosis chart's series. The app called this third party DIRECTLY from the browser
    // until now, and the lasso API's CORS allow-list names only the two production origins
    // (www.varmelast.dk and varmelast.dk) - so the call worked live and failed with a CORS error
    // on every other origin, which is what VU-65 reported. Proxying it here makes the request
    // same-origin, which a third party's allow-list cannot block, and takes the lasso host off
    // the browser's critical path entirely.
    //
    // The parameter names are the app's, which are also the lasso API's - startTime and endTime -
    // so they are passed through unchanged. The historical route above uses from/to because THAT
    // endpoint's upstream does; this one must not be "tidied" to match it.
    //
    // It is keyed by its own constant rather than by the heat-data settings: the lasso API is a
    // different upstream from the live-data one, it takes no API key, and an editor pointing the
    // prognosis chart somewhere else is not a thing that should be possible.
    [HttpGet("/api/v1/heatdata/prognosis")]
    public async Task<IActionResult> GetPrognosis(string? startTime, string? endTime, CancellationToken cancellationToken)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(startTime)) query.Add("startTime=" + Uri.EscapeDataString(startTime));
        if (!string.IsNullOrWhiteSpace(endTime)) query.Add("endTime=" + Uri.EscapeDataString(endTime));

        // Pure pass-through: every field is the lasso API's, the same as revisionplan.
        JsonElement? upstream = await _upstream.GetAsync(
            LassoBaseUrl, new[] { "api/prognosis/overall" }, string.Join("&", query), cancellationToken);

        return Ok(upstream is null ? new { } : upstream.Value.Clone());
    }

    // GET /api/v1/heatdata/revisionplan
    //
    // No contextSite on this one - the app does not send it here, and neither does the upstream
    // care about it. Pure pass-through: every field is the upstream's.
    [HttpGet("/api/v1/heatdata/revisionplan")]
    public async Task<IActionResult> GetRevisionPlan(CancellationToken cancellationToken)
    {
        (string baseUrl, _) = GetSettings();
        JsonElement? upstream = await _upstream.GetAsync(baseUrl, new[] { "api/v1/revisionplan", "api/v1/heatdata/revisionplan" }, query: null, cancellationToken);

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
                ["key"] = Text(plant, "key"),
                ["title"] = Text(plant, "title"),
                ["text"] = Text(plant, "text"),
                ["link"] = MapLink(plant.GetValue<string>("link")),
                ["posX"] = Text(plant, "posX"),
                ["posY"] = Text(plant, "posY"),
                ["backgroundColor"] = Text(plant, "backgroundColor"),
                ["borderColor"] = Text(plant, "borderColor"),
                ["type"] = Text(plant, "type"),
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
                ["key"] = Text(mapping, "key"),
                ["title"] = Text(mapping, "title"),
                ["units"] = Text(mapping, "units"),
                ["sortOrder"] = mapping.GetValue<int>("sortOrder"),
                ["backgroundColor"] = Text(mapping, "backgroundColor"),
                ["borderColor"] = Text(mapping, "borderColor"),
                ["showOnGraph"] = mapping.GetValue<bool>("showOnGraph"),
                ["showOnGraphLegend"] = mapping.GetValue<bool>("showOnGraphLegend"),
            });
        }

        return mappings;
    }

    // ---- plumbing -------------------------------------------------------------

    // The dictionary as the app reads it: seven groups, each with its own fixed set of keys, built
    // from the dictionary node. Returns null when there is no node, which the caller turns into the
    // empty-but-valid body above.
    private Dictionary<string, object?>? BuildDictionary()
    {
        IContent? node = HeatDataDictionaryNode();
        if (node is null)
        {
            return null;
        }

        // da, explicitly. The dictionary is the one culture-variant heat-data collection, and a read
        // without a culture is a read of whatever culture the request happens to be in: the live site
        // serves Danish, and an English translation of every string is a separate content task.
        string culture = DictionaryCulture;

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["header"] = Group(node, culture, ("view", "headerView"), ("mapView", "headerMapView"), ("historicalDataView", "headerHistoricalDataView"), ("info", "headerInfo"), ("infoText", "headerInfoText")),
            ["mobileHeader"] = Group(node, culture, ("info", "mobileHeaderInfo"), ("infoText", "mobileHeaderInfoText")),
            ["legend"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["plantTitle"] = PlantTitles(node),
                ["linesTitle"] = Text(node, "legendLinesTitle", culture),
                ["infoPanelLinkTitle"] = Text(node, "legendInfoPanelLinkTitle", culture),
                ["infoPanelTitle"] = Text(node, "legendInfoPanelTitle", culture),
                ["infoPanelText"] = Text(node, "legendInfoPanelText", culture),
                ["infoPanelShortText"] = Text(node, "legendInfoPanelShortText", culture),
                ["dataUpdatedPrefix"] = Text(node, "legendDataUpdatedPrefix", culture),
                ["consumption"] = Text(node, "legendConsumption", culture),
            },
            ["production"] = Group(node, culture, ("title", "productionTitle"), ("total", "productionTotal"), ("explanation", "productionExplanation")),
            ["localProduction"] = Group(node, culture, ("title", "localProductionTitle")),
            ["accumulator"] = Group(node, culture, ("title", "accumulatorTitle"), ("increasing", "accumulatorIncreasing"), ("decreasing", "accumulatorDecreasing")),
            ["datePicker"] = Group(node, culture, ("title", "datePickerTitle"), ("selectDate", "datePickerSelectDate"), ("from", "datePickerFrom"), ("to", "datePickerTo")),
        };
    }

    // One group of the response: the keys the app reads by that name, each read off the node by its
    // property alias. Written out as pairs rather than by reflection so a new property cannot become
    // a new key the app has never heard of.
    private static Dictionary<string, object?> Group(IContent node, string culture, params (string Key, string Alias)[] values)
    {
        var group = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach ((string key, string alias) in values)
        {
            group[key] = Text(node, alias, culture);
        }

        return group;
    }

    // The map legend's entries, as the app reads them: title, background and isSmall.
    //
    // Read from the block list's own stored JSON, and in LAYOUT order rather than contentData order:
    // reordering the list in the backoffice rewrites the layout and leaves contentData alone, so
    // reading contentData directly would silently ignore an editor's reorder. Both background forms
    // survive - the colour names for the three full-size entries and the hex for the seven small
    // map-only pins.
    private static List<Dictionary<string, object?>> PlantTitles(IContent node)
    {
        var entries = new List<Dictionary<string, object?>>();
        string? stored = node.GetValue<string>("plantTitle", DictionaryCulture);
        if (string.IsNullOrWhiteSpace(stored))
        {
            return entries;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(stored);
            JsonElement root = document.RootElement;

            // contentKey -> entry, so the layout's order can drive what is emitted.
            var byKey = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (root.TryGetProperty("contentData", out JsonElement contentData) && contentData.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in contentData.EnumerateArray())
                {
                    if (entry.TryGetProperty("contentKey", out JsonElement contentKey) && contentKey.ValueKind == JsonValueKind.String)
                    {
                        byKey[contentKey.GetString() ?? string.Empty] = entry;
                    }
                }
            }

            if (root.TryGetProperty("layout", out JsonElement layout)
                && layout.ValueKind == JsonValueKind.Object
                && layout.TryGetProperty("Umbraco.BlockList", out JsonElement blocks)
                && blocks.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement block in blocks.EnumerateArray())
                {
                    if (!block.TryGetProperty("contentKey", out JsonElement key) || key.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    if (!byKey.TryGetValue(key.GetString() ?? string.Empty, out JsonElement entry))
                    {
                        continue;
                    }

                    entries.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["title"] = JsonText(entry, "title"),
                        ["background"] = JsonText(entry, "background"),
                        ["isSmall"] = entry.TryGetProperty("isSmall", out JsonElement isSmall) && isSmall.ValueKind == JsonValueKind.True,
                    });
                }
            }
        }
        catch (JsonException)
        {
            // A dictionary whose plant title list is not valid JSON renders as an empty list rather
            // than a 500: the rest of the dictionary is still worth showing.
        }

        return entries;
    }

    // The dictionary node, if an editor (or the seed) has created one.
    private IContent? HeatDataDictionaryNode()
    {
        IContentType? type = _contentTypeService.Get("varmelastHeatDataDictionary");
        if (type is null)
        {
            return null;
        }

        return _contentService.GetPagedOfType(type.Id, 0, 10, out _, null!, null)
            .FirstOrDefault(c => !c.Trashed);
    }

    // The culture the dictionary is served in.
    // The prognosis chart's upstream (VU-65). A constant because nothing about it is configurable by
    // design: it is a third party we do not control, an editor cannot re-point the chart, and a
    // setting that pointed at the wrong host would silently empty the chart rather than fail.
    private const string LassoBaseUrl = "https://app-lasso-api-prod-001.azurewebsites.net";

    private const string DictionaryCulture = "da";

    // Every text field the app reads, as a string rather than a null. Umbraco stores an empty textbox
    // value as null, and the live API emits an empty string for exactly those fields (borderColor
    // and type on 31 of 31 entries, text on the 10 objects with no panel) - so the endpoint emits ""
    // for them. A cleared property in the backoffice then also renders the way the live site does
    // instead of handing the app a null to concatenate.
    private static string Text(IContent node, string alias) =>
        Markup(node.GetValue<string>(alias) ?? string.Empty);

    // The culture-aware read, for the dictionary - the one culture-variant heat-data collection.
    // The argument order is (alias, culture), which is the order Umbraco's own IContent extension
    // takes, and the reason a null culture throws for a variant property rather than reading a
    // default.
    private static string Text(IContent node, string alias, string culture) =>
        Markup(node.GetValue<string>(alias, culture) ?? string.Empty);

    // Rich text, unwrapped from the Rich Text Editor's own JSON envelope.
    //
    // Umbraco's rich text editor is Tiptap-based, and it stores a value it has SAVED as
    // {"markup": "<p>...</p>", "blocks": {...}, "expose": [...]} - while a value written by code (a
    // seed, an import) stays the plain HTML until an editor opens that node and saves it. So the
    // same property can hold either form, and both have to read as markup: without this, an
    // editor's first save turns the app's info panel into escaped JSON, which is exactly what
    // happened to the two map objects that had been edited.
    //
    // Plain text passes through untouched, which is what the other 20-odd fields are: the envelope
    // starts with '{', and an HTML string starts with '<'.
    private static string Markup(string stored)
    {
        string trimmed = stored.TrimStart();
        if (!trimmed.StartsWith("{", StringComparison.Ordinal))
        {
            return stored;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(trimmed);
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("markup", out JsonElement markup)
                && markup.ValueKind == JsonValueKind.String)
            {
                return markup.GetString() ?? stored;
            }
        }
        catch (JsonException)
        {
            // Not the envelope - a plain value that happens to start with '{'. Emitted as-is rather
            // than dropped: a string the reader cannot interpret is still better than an empty panel.
        }

        return stored;
    }

    // The link a map object carries, as the app reads it: three fields by name, read
    // unconditionally. map-plant.component.html evaluates plant.link.text for EVERY pin, including
    // the ones with no link, so an absent link has to be an object with three empty strings rather
    // than null - link.src is evaluated next to it.
    //
    // The Multi URL Picker stores a JSON array of link objects; it is read back as that JSON rather
    // than through a .NET type, because the property editor hands the stored string back verbatim
    // and converting it is the reader's job. The three fields are matched case-insensitively, which
    // is not padding: the seed writes the backoffice's own camelCase shape, and any node seeded
    // before that stores PascalCase, so both have to read identically - a link the endpoint cannot
    // read is a link the map silently does not render.
    private static Dictionary<string, object?> MapLink(string? stored)
    {
        var link = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["src"] = string.Empty,
            ["target"] = string.Empty,
            ["text"] = string.Empty,
        };

        if (string.IsNullOrWhiteSpace(stored))
        {
            return link;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(stored);
            if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() == 0)
            {
                return link;
            }

            // First-wins: the app renders one link in the panel, so a second entry would be a second
            // opinion about the same sentence.
            JsonElement first = document.RootElement[0];
            link["src"] = JsonText(first, "url");
            link["target"] = JsonText(first, "target");
            link["text"] = JsonText(first, "name");
        }
        catch (JsonException)
        {
            // A stored link that is not valid JSON renders as no link rather than a 500 on a page
            // that draws 31 pins: one bad property must not take the whole map down.
        }

        return link;
    }

    private static string JsonText(JsonElement element, string name)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) && property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString() ?? string.Empty;
            }
        }

        return string.Empty;
    }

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

    // The upstream base URL and context-site key. The base URL is CONFIG first, then content: which
    // upstream to call is an environment fact (local dev runs the API on this machine, production
    // calls the live site), and an environment fact that lives only in shared content has to be
    // edited in the backoffice on every machine and then shipped to production by accident.
    //
    // An empty base URL is not a harmless empty: the upstream is called with it as a relative URL,
    // which cannot resolve, so every heat-data endpoint degrades rather than failing loudly. Hence
    // the config-wins, content-falls-back shape rather than the other way round.
    //
    // The context-site key stays content-only - it is genuinely editorial, not environmental.
    private (string BaseUrl, string ContextSite) GetSettings()
    {
        IContent? siteRoot = _contentService.GetRootContent()
            .FirstOrDefault(c => c.ContentType.Alias == "siteRoot");

        // Read with the culture named explicitly. siteRoot is culture-variant (VU-7), so every property on
        // it is - and a culture-less read of a culture-variant property returns the INVARIANT value,
        // which for these settings is always empty, however carefully an editor fills the tab in.
        // That is not hypothetical: it is why the live sensor fields were null on every install.
        //
        // The default language is the one to name: it is what an editor editing the tab in the
        // backoffice writes. An editor who changes the setting while viewing another language
        // changes that language's copy, which this read will not see - the same trap the dictionary
        // endpoint's read has, and the reason both name the same constant.
        string fromConfig = _configuration["HeatData:ApiHost"] ?? string.Empty;
        string fromContent = siteRoot?.GetValue<string>("heatDataApiHost", DictionaryCulture) ?? string.Empty;
        string baseUrl = !string.IsNullOrWhiteSpace(fromConfig) ? fromConfig : fromContent;

        string contextSite = siteRoot?.GetValue<string>("heatDataApiContextSite", DictionaryCulture) ?? "varmelast_dk";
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