using System.Text.Json;

namespace Varmelast.Umbraco.EventHandlers;

// The heat-data dictionary (VU-63): every string the app displays, in the live API's own response
// order, grouped exactly as the response groups them.
//
// This file is the DATA of the migration and SiteStructureBootstrapper is the wiring, as the map
// objects' and the legend's seeds are - and for the same reasons: the bootstrapper is where every
// type in the site is created, and this is a one-time import that stops being the source of truth
// the moment an editor changes a string in the backoffice.
//
// The payload is the live /api/v1/heatdata/dictionary response's own values, so a reader can diff
// it against the live site, and every non-ASCII character is written as a Unicode escape to keep
// this source file pure ASCII.
//
// The alias is the response path with the group prefixed (header.infoText -> headerInfoText), which
// is what keeps the two groups that both carry info/infoText from colliding. The value is emitted
// verbatim - HTML entities and markup included, because the app renders them as markup and the
// live API returns them exactly like this.
internal sealed record HeatDataDictionaryValue(string Alias, string Group, string Key, string Value);

// One entry of legend.plantTitle - the only field in the dictionary that is not a flat string.
// background is a colour NAME for the three full-size legend entries and a HEX for the seven small
// map-only pins, and both forms are carried verbatim: the map's paint lookup reads the name through
// its own list and falls back to the hex, so normalising either way would change what it draws.
internal sealed record HeatDataDictionaryPlantTitle(string Title, string Background, bool IsSmall);

internal static class HeatDataDictionarySeed
{
    // PropertyNameCaseInsensitive so the payload can keep the live API's own field names.
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static HeatDataDictionaryValue[] Values { get; } =
        JsonSerializer.Deserialize<HeatDataDictionarySeedPayload>(Json, Options)?.Values ?? Array.Empty<HeatDataDictionaryValue>();

    public static HeatDataDictionaryPlantTitle[] PlantTitle { get; } =
        JsonSerializer.Deserialize<HeatDataDictionarySeedPayload>(Json, Options)?.PlantTitle ?? Array.Empty<HeatDataDictionaryPlantTitle>();

    private sealed record HeatDataDictionarySeedPayload(HeatDataDictionaryValue[] Values, HeatDataDictionaryPlantTitle[] PlantTitle);

    // The live payload, verbatim.
    private const string Json =
        """
        {
          "values": [
            {
              "alias": "headerView",
              "group": "header",
              "key": "view",
              "value": "Visning"
            },
            {
              "alias": "headerMapView",
              "group": "header",
              "key": "mapView",
              "value": "Oversigt"
            },
            {
              "alias": "headerHistoricalDataView",
              "group": "header",
              "key": "historicalDataView",
              "value": "Historisk data"
            },
            {
              "alias": "headerInfo",
              "group": "header",
              "key": "info",
              "value": "Live data vises med 90 minutters forsinkelse og opdateres hvert 5. minut. Historisk data opdateres med 150 minutters forsinkelse."
            },
            {
              "alias": "headerInfoText",
              "group": "header",
              "key": "infoText",
              "value": "<p>Klik p&aring; ikonerne for mere information for mere information om de enkelte anl&aelig;g. Den stiplede linjes bev&aelig;gelse indikerer, om varmen aktuelt flyttes fra VEKS til CTR eller fra CTR til VEKS.</p>"
            },
            {
              "alias": "mobileHeaderInfo",
              "group": "mobileHeader",
              "key": "info",
              "value": "Aktuelt varmeforbrug og varmeproduktion"
            },
            {
              "alias": "mobileHeaderInfoText",
              "group": "mobileHeader",
              "key": "infoText",
              "value": "<p>Data vises med 90 minutters forsinkelse og opdateres hvert 5. minut.</p>"
            },
            {
              "alias": "legendLinesTitle",
              "group": "legend",
              "key": "linesTitle",
              "value": "Transmissionsledning"
            },
            {
              "alias": "legendInfoPanelLinkTitle",
              "group": "legend",
              "key": "infoPanelLinkTitle",
              "value": "L\u00e6s mere om beregning af CO2"
            },
            {
              "alias": "legendInfoPanelTitle",
              "group": "legend",
              "key": "infoPanelTitle",
              "value": "Data info"
            },
            {
              "alias": "legendInfoPanelText",
              "group": "legend",
              "key": "infoPanelText",
              "value": "<p>Data vises med 90 minutters forsinkelse og opdateres hvert 5. minut. Opg&oslash;relsen af CO2 viser CO2-udledning fra varmeproduktion inklusiv elforbrug til at transportere varmen i fjernvarmenettene.</p>\n<p>&nbsp;</p>\n<p>Alle emissioner er opgjort efter seneste Milj&oslash;deklaration for transmissionsnettet. Milj&oslash;deklarationen udgives i 2. kvartal efter kalender&aring;rets oph&oslash;r og er udarbejdet af VEKS, CTR &amp; HOFOR. Samtlige CO2-emissioner er opgjort i CO2-&aelig;kvivalenter, dvs. inkl. metan og lattergas. CO2-emissionerne opdateret &aring;rligt.</p>\n<p>&nbsp;</p>\n<p>For kraftvarme- og affaldsenergianl&aelig;g er CO2-emissionerne m&aring;lte v&aelig;rdier og br&aelig;ndselsforbruget er opgjort ved 200% metoden. CO2-emissionerne for spidslastanl&aelig;g og biogas er opgjort p&aring; baggrund af beregnede v&aelig;rdier. For el anvendes der i Milj&oslash;deklarationen 200% metoden fra Energinets Milj&oslash;redeg&oslash;relse.</p>\n<p>&nbsp;</p>\n<p>L&aelig;s mere om Milj&oslash;deklarationen <a href=\"https://www.hofor.dk/baeredygtige-byer/beregn-co2/miljoedeklarationer/miljoedeklaration-for-fjernvarme/\">her</a>.</p>\n<p><strong>&nbsp;</strong></p>\n<p><strong>Opdateringer</strong></p>\n<p>D. 25-07-23 blev CO2-opg&oslash;relsen &aelig;ndret fra at anvende Energistyrelsens standardemissionsfaktorer, til at anvende seneste Milj&oslash;deklaration. Der ses derfor et spring i CO2-udledningen f&oslash;r og efter denne dato.</p>\n<p>&nbsp;</p>\n<p>D. 13-11-20 blev beregningen af elforbruget til systemets pumper berigtiget. </p>\n<p>&nbsp;</p>\n<p>&nbsp;</p>"
            },
            {
              "alias": "legendInfoPanelShortText",
              "group": "legend",
              "key": "infoPanelShortText",
              "value": "39 gas og oliekedler er ikke vist p\u00e5 kortet"
            },
            {
              "alias": "legendDataUpdatedPrefix",
              "group": "legend",
              "key": "dataUpdatedPrefix",
              "value": "Data opdateret"
            },
            {
              "alias": "legendConsumption",
              "group": "legend",
              "key": "consumption",
              "value": "Forbrug"
            },
            {
              "alias": "productionTitle",
              "group": "production",
              "key": "title",
              "value": "Produktion"
            },
            {
              "alias": "productionTotal",
              "group": "production",
              "key": "total",
              "value": "Produktion i alt *"
            },
            {
              "alias": "productionExplanation",
              "group": "production",
              "key": "explanation",
              "value": "*eksklusive op- og afladning p\u00e5 varmelagre"
            },
            {
              "alias": "localProductionTitle",
              "group": "localProduction",
              "key": "title",
              "value": "Lokal produktion"
            },
            {
              "alias": "accumulatorTitle",
              "group": "accumulator",
              "key": "title",
              "value": "Varmelagre"
            },
            {
              "alias": "accumulatorIncreasing",
              "group": "accumulator",
              "key": "increasing",
              "value": "<b>Afladning:</b> Lagret varme bruges i nettet"
            },
            {
              "alias": "accumulatorDecreasing",
              "group": "accumulator",
              "key": "decreasing",
              "value": "<b>Opladning:</b> Varme oplagres til senere brug"
            },
            {
              "alias": "datePickerTitle",
              "group": "datePicker",
              "key": "title",
              "value": "Datointerval"
            },
            {
              "alias": "datePickerSelectDate",
              "group": "datePicker",
              "key": "selectDate",
              "value": "V\u00e6lg dato"
            },
            {
              "alias": "datePickerFrom",
              "group": "datePicker",
              "key": "from",
              "value": "Fra"
            },
            {
              "alias": "datePickerTo",
              "group": "datePicker",
              "key": "to",
              "value": "Til"
            }
          ],
          "plantTitle": [
            {
              "title": "Kraftvarmeanl\u00e6g",
              "background": "green",
              "isSmall": false
            },
            {
              "title": "Affaldsenergianl\u00e6g",
              "background": "blue",
              "isSmall": false
            },
            {
              "title": "Varmelager",
              "background": "brown",
              "isSmall": false
            },
            {
              "title": "Varmepumper",
              "background": "#D9CA48",
              "isSmall": true
            },
            {
              "title": "Industriel overskudsvarme",
              "background": "#CB6D15",
              "isSmall": true
            },
            {
              "title": "Overskudsvarme datacentre",
              "background": "#9C62A5",
              "isSmall": true
            },
            {
              "title": "Biogas",
              "background": "#088484",
              "isSmall": true
            },
            {
              "title": "Solvarme",
              "background": "#136338",
              "isSmall": true
            },
            {
              "title": "Spidslast biomasse",
              "background": "#FFD030",
              "isSmall": true
            },
            {
              "title": "Elkedler",
              "background": "#F78E12",
              "isSmall": true
            }
          ]
        }
        """;
}
