using System.Text.Json;

namespace Varmelast.Umbraco.EventHandlers;

// The heat-data legend's value mappings (VU-62): one record per sensor key, with the label, units,
// sort order and chart colours the chart and its legend render.
//
// This file is the DATA of the migration and SiteStructureBootstrapper is the wiring, exactly as
// HeatDataPlantSeed is - and for the same reasons: the bootstrapper is where every type in the site
// is created, and this is a one-time import that stops being the source of truth the moment an
// editor changes a label in the backoffice.
//
// The payload is the live API's own legend array, so a reader can diff it against
// https://www.varmelast.dk/api/v1/heatdata field for field, and every non-ASCII character is written
// as a \u escape to keep this source file pure ASCII.
//
// A field the Sitecore template carries is deliberately NOT here: "Add to production summary". It is
// not in today's API response, so it has no value to seed and no place in the payload - the
// content type carries it for the legacy data's sake and the endpoint still does not emit it. See
// EnsureHeatDataValueMappingTypeAsync.
internal sealed record HeatDataValueMapping(
    string Key,
    string Title,
    string Units,
    int SortOrder,
    string BackgroundColor,
    string BorderColor,
    bool ShowOnGraph,
    bool ShowOnGraphLegend);

internal static class HeatDataValueMappingSeed
{
    // PropertyNameCaseInsensitive so the payload can keep the live API's own field names
    // (sortOrder, showOnGraphLegend) instead of being renamed to C# casing.
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    // The live API's own order, which is the order the endpoint emits and the chart stacks.
    public static HeatDataValueMapping[] Mappings { get; } =
        JsonSerializer.Deserialize<HeatDataValueMapping[]>(Json, Options) ?? Array.Empty<HeatDataValueMapping>();

    // The live payload, verbatim, in the live order. backgroundColor and borderColor are empty on
    // some entries and are carried as they are: they are in the API's contract, so dropping them
    // from the seed would drop them from the response the first time an editor fills one in.
    //
    // sortOrder is a number and is carried even where several entries share the same value (three
    // share 0, two share 2). Normalising it here would change the order the live chart draws in.
    private const string Json =
        """
        [
          {
            "key": "BE-EO-CTR-EFF",
            "title": "CTR",
            "units": "MJ/s",
            "sortOrder": 0,
            "backgroundColor": "",
            "borderColor": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "DAP-VEKS-FORBRUG-EFF",
            "title": "VEKS",
            "units": "MJ/s",
            "sortOrder": 0,
            "backgroundColor": "",
            "borderColor": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "TOTAL",
            "title": "Produktion i alt",
            "units": "MJ/s",
            "sortOrder": 0,
            "backgroundColor": "",
            "borderColor": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "BE-VL-AFFALD-EF",
            "title": "Affaldsenergianl\u00e6g",
            "units": "MJ/s",
            "sortOrder": 1,
            "backgroundColor": "rgba(55, 118, 135, 1)",
            "borderColor": "#377687",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-KRAFTV-EF",
            "title": "Kraftvarmeanl\u00e6g",
            "units": "MJ/s",
            "sortOrder": 2,
            "backgroundColor": "rgba(71,186,107, 1)",
            "borderColor": "#47ba6b",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "LOCAL",
            "title": "Lokal produktion",
            "units": "MJ/s",
            "sortOrder": 2,
            "backgroundColor": "rgba(183, 238, 35, 1)",
            "borderColor": "#B7EE23",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "BE-VL-BIO-EF",
            "title": "Spidslast biomasse",
            "units": "MJ/s",
            "sortOrder": 3,
            "backgroundColor": "rgba(255, 208, 42, 1)",
            "borderColor": "#FFD02A",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-SPIDS-GAS-EF",
            "title": "Spidslast gas",
            "units": "MJ/s",
            "sortOrder": 4,
            "backgroundColor": "rgba(90, 24, 84, 1)",
            "borderColor": "#5A1854",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-SPIDS-OLIE-EF",
            "title": "Spidslast olie",
            "units": "MJ/s",
            "sortOrder": 5,
            "backgroundColor": "rgba(249, 32, 59, 1)",
            "borderColor": "#F9203B",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-EVO-EF",
            "title": "Elkedler",
            "units": "MJ/s",
            "sortOrder": 6,
            "backgroundColor": "rgba(255, 123, 29, 1)",
            "borderColor": "#FF7B1D",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-VP-EF",
            "title": "Varmepumper",
            "units": "MJ/s",
            "sortOrder": 7,
            "backgroundColor": "rgba(217, 202, 72, 1)",
            "borderColor": "#d9ca48",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-IO-EF",
            "title": "Industriel overskudsvarme",
            "units": "MJ/s",
            "sortOrder": 8,
            "backgroundColor": "rgba(203, 109, 21, 1)",
            "borderColor": "#CB6D15",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-OD-EF",
            "title": "Overskudsvarme datacentre",
            "units": "MJ/s",
            "sortOrder": 9,
            "backgroundColor": "rgba(156, 98, 165, 1)",
            "borderColor": "#9C62A5",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-BG-EF",
            "title": "Biogas",
            "units": "MJ/s",
            "sortOrder": 10,
            "backgroundColor": "rgba(156, 132, 132, 1)",
            "borderColor": "#9C8484",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-SOL-EF",
            "title": "Solvarme",
            "units": "MJ/s",
            "sortOrder": 11,
            "backgroundColor": "rgba(19, 99, 56, 1)",
            "borderColor": "#136338",
            "showOnGraph": true,
            "showOnGraphLegend": true
          },
          {
            "key": "BE-VL-TOTAL-FAK",
            "title": "CO2 - Udledning",
            "units": "Kg/GJ",
            "sortOrder": 12,
            "backgroundColor": "",
            "borderColor": "#063D42",
            "showOnGraph": false,
            "showOnGraphLegend": true
          }
        ]
        """;
}
