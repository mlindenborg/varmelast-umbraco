using System.Text.Json;

namespace Varmelast.Umbraco.EventHandlers;

// The heat map's objects (VU-61): every plant, heat pump, tank and biogas site the heat-data app
// draws on the map, with its screen position, info-panel text and outbound link.
//
// This file is the DATA of the migration and SiteStructureBootstrapper is the wiring. They are
// separate because the bootstrapper is where every type in the site is created and 31 records of
// prose and HTML are not type wiring - and because this is a one-time import: once an editor has
// moved a pin or rewritten a panel in the backoffice, this file stops being the source of truth and
// becomes the record of what was migrated. Nothing here runs again after the first boot.
//
// The payload is JSON rather than C# initialisers for two reasons. It is the shape the live API
// emits, so a reader can diff it against the objects array of
// https://www.varmelast.dk/api/v1/heatdata field for field. And every non-ASCII character in it is
// written as a \u escape, which is what keeps this source file pure ASCII: rich text in Danish in a
// hand-edited C# file is exactly how a source file ends up double-encoded, and the content of a
// map panel is not allowed to become garbage because of an editor's save.
internal sealed record HeatDataPlantLink(string Src, string Target, string Text);

// Field-for-field the live API's objects entries. posX and posY are STRINGS, as they are in the
// API's own payload, and the app coerces them with + - so a number type here would buy nothing and
// risk a regression.
internal sealed record HeatDataPlant(
    string Key,
    string Title,
    string Text,
    HeatDataPlantLink? Link,
    string PosX,
    string PosY,
    string BackgroundColor,
    string BorderColor,
    string Type,
    bool ShowOnGraph,
    bool ShowOnGraphLegend);

internal static class HeatDataPlantSeed
{
    // PropertyNameCaseInsensitive so the payload can keep the live API's own field names
    // (backgroundColor, showOnGraphLegend) instead of being renamed to C# casing.
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    // The live API's own order, which is the order the endpoint emits and the map draws.
    public static HeatDataPlant[] Plants { get; } =
        JsonSerializer.Deserialize<HeatDataPlant[]>(Json, Options) ?? Array.Empty<HeatDataPlant>();

    // The live payload, verbatim. borderColor is carried even though every live entry has it empty
    // and both showOnGraph flags are false everywhere: all three are in the API's contract, so
    // leaving them out of the seed would drop them from the response the first time an editor fills
    // one in.
    private const string Json =
        """
        [
          {
            "key": "AMAGER",
            "title": "Amagerv\u00e6rket",
            "text": "<p>Amagerv\u00e6rket er ejet af Hofor Energiproduktion. V\u00e6rket best\u00e5r af to biomassefyrede kraftvarmeblokke,\nAMV1 og AMV4. Den samlede kapacitet er p\u00e5 810 MJ/s fjernvarme. <br />\n<br />\nBegge blokke leverer fjernvarme til CTR's transmissionsnet.\nDer er herudover placeret et varmelager ved Amagerv\u00e6rket.</p>",
            "link": {
              "src": "https://www.hofor.dk/baeredygtige-byer/amagervaerket/",
              "target": "_blank",
              "text": "L\u00e6s mere om Amagerv\u00e6rket"
            },
            "posX": "1070",
            "posY": "310",
            "backgroundColor": "green",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "ARC",
            "title": "ARC, Amager Ressource Center",
            "text": "<p>Amager Ressource Center, ARC, br\u00e6nder restaffald fra ca. 600.000 borgere og 68.000 virksomheder.\nDen samlede varmekapacitet er 250 MJ/s.\n</p>\n<p>Processen best\u00e5r af to linjer for ovnlinjer: Linjerne har hver deres r\u00f8grens, men har f\u00e6lles turbine, varmevekslere, kondensering og vandbehandling.\nARC leverer b\u00e5de varme direkte til 25 bar transmissionsnettet og til 10 bar distributionsnettet p\u00e5 Amager.</p>",
            "link": {
              "src": "https://www.a-r-c.dk/",
              "target": "_blank",
              "text": "L\u00e6s mere om ARC"
            },
            "posX": "1048",
            "posY": "280",
            "backgroundColor": "blue",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "ARGO",
            "title": "ARGO - Roskilde Kraftvarmev\u00e6rk",
            "text": "<p>ARGO er et affaldsenergianl\u00e6g, der best\u00e5r af to ovnanl\u00e6g. Hver ovn har egen kedel og turbine.\nDen samlede fjernvarmekapacitet er 120 MJ/s. Begge ovne leverer fjernvarme direkte til VEKS' transmissionsnet, og derudover kan den ene ovn ogs\u00e5 levere direkte til Roskildes distributionsnet.</p>",
            "link": {
              "src": "https://argo.dk/erhverv/roskilde-kraftvarmevaerk/",
              "target": "_blank",
              "text": "L\u00e6s mere om ARGO"
            },
            "posX": "214",
            "posY": "390",
            "backgroundColor": "blue",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "AVD",
            "title": "Aved\u00f8rev\u00e6rket",
            "text": "<p>Aved\u00f8rev\u00e6rket er ejet af \u00d8rsted.\nV\u00e6rket best\u00e5r af to kraftvarmeblokke, AVV1 og AVV2. Den samlede kapacitet er p\u00e5 880 MJ/s fjernvarme.\nAved\u00f8rev\u00e6rket bruger prim\u00e6rt biomasse som br\u00e6ndsel, men kan ogs\u00e5 delvist br\u00e6nde kul og naturgas.\n</p>\n<p>Der er yderligere placeret et varmelager ved Aved\u00f8rev\u00e6rket.</p>",
            "link": {
              "src": "https://orsted.com/da/our-business/bioenergy/electricity-and-heat-production",
              "target": "_blank",
              "text": "L\u00e6s mere om Aved\u00f8rev\u00e6rket"
            },
            "posX": "800",
            "posY": "497",
            "backgroundColor": "green",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "CITY2",
            "title": "City 2 Fjernk\u00f8ling varmepumpe",
            "text": "",
            "link": null,
            "posX": "490",
            "posY": "455",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "COPMARK",
            "title": "Copenhagen Markets Varmepumpe",
            "text": "",
            "link": null,
            "posX": "475",
            "posY": "465",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "CPKELKO",
            "title": "CP Kelko overskudsvarme",
            "text": "",
            "link": null,
            "posX": "360",
            "posY": "650",
            "backgroundColor": "#CB6D15",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "ECFJERN",
            "title": "Energicentralen Fjernk\u00f8ling Varmepumpe",
            "text": "",
            "link": null,
            "posX": "454",
            "posY": "449",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "FVAND",
            "title": "Frederiksberg vandv\u00e6rk (varmepumpe)",
            "text": "",
            "link": null,
            "posX": "960",
            "posY": "250",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "GLC2",
            "title": "GLC2 elkedel",
            "text": "",
            "link": null,
            "posX": "790",
            "posY": "135",
            "backgroundColor": "#F78E12",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "GLOBALC",
            "title": "Global Connect varmepumpe",
            "text": "",
            "link": null,
            "posX": "480",
            "posY": "440",
            "backgroundColor": "#9C62A5",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "HEDEHUSENESOL",
            "title": "Hedehusene solvarme",
            "text": "",
            "link": null,
            "posX": "365",
            "posY": "385",
            "backgroundColor": "#136338",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "HTD",
            "title": "H\u00f8je T\u00e5strup Damvarmelager",
            "text": "<p>Damvarmelageret op- og aflader 25-30 gange \u00e5rligt. Lageret oplades fra transmissionsnettets varme og afgiver varmen (afladning) til det lokale fjernvarmenet i H\u00f8je Taastrup. Lageret rummer 70.000 kubikmeter vand og har en op- og afladningskapacitet p\u00e5 30 MJ/s. Energim\u00e6ssigt har anl\u00e6gget en lagerkapacitet p\u00e5 3.300 MWh.</p>",
            "link": null,
            "posX": "425",
            "posY": "351",
            "backgroundColor": "brown",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "ISHOEJ",
            "title": "Ish\u00f8j Biomasse",
            "text": "",
            "link": null,
            "posX": "665",
            "posY": "490",
            "backgroundColor": "#FFD030",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "KOEGE",
            "title": "K\u00f8ge Kraftvarmev\u00e6rk",
            "text": "<p>K\u00f8ge Kraftvarmev\u00e6rk er ejet af VEKS. V\u00e6rket best\u00e5r af en tr\u00e6fyret kedel, der bruger biomasse som eksempelvis tr\u00e6flis, slibest\u00f8v, savsmuld og olivenkerner som br\u00e6ndsel. </p>\n<p>K\u00f8ge Kraftvarmev\u00e6rks varmekapacitet er 54 MJ/s. V\u00e6rket forsyner fjernvarmenettet i K\u00f8ge og leverer varme til VEKS\u2019 transmissionsnet.</p>",
            "link": {
              "src": "https://www.veks.dk/da/om-veks/varmeproduktion/koege-kraftvarmevaerk",
              "target": "_blank",
              "text": "L\u00e6s mere om K\u00f8ge Kraftvarmev\u00e6rk"
            },
            "posX": "364",
            "posY": "714",
            "backgroundColor": "green",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "KOPFUR",
            "title": "Kopenhagen Fur",
            "text": "",
            "link": null,
            "posX": "680",
            "posY": "310",
            "backgroundColor": "#CB6D15",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "LYNETTEN",
            "title": "Lynetten Renseanl\u00e6g (overskudsvarme)",
            "text": "",
            "link": null,
            "posX": "1100",
            "posY": "365",
            "backgroundColor": "#CB6D15",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "MGRUND",
            "title": "M\u00f8lleholmen grundvand varmepumpe",
            "text": "",
            "link": null,
            "posX": "508",
            "posY": "400",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "NORDEA",
            "title": "Nordea varmepumpe",
            "text": "",
            "link": null,
            "posX": "490",
            "posY": "393",
            "backgroundColor": "#9C62A5",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "NOVOZYMES",
            "title": "Novozymes Overskudsvarme",
            "text": "",
            "link": null,
            "posX": "948",
            "posY": "230",
            "backgroundColor": "#CB6D15",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "NYC",
            "title": "NYC Elkedel",
            "text": "",
            "link": null,
            "posX": "880",
            "posY": "105",
            "backgroundColor": "#F78E12",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "ORESTED",
            "title": "H.C. \u00d8rsted V\u00e6rket",
            "text": "<p>H.C. \u00d8rsted V\u00e6rket er ejet af \u00d8rsted. V\u00e6rket blev idriftsat i 1920 og var dengang Danmarks st\u00f8rste elv\u00e6rk.\nI dag bruges v\u00e6rket som spids- og reservelast. Kraftv\u00e6rkets samlede effekt er 80 MJ/s fjernvarme.</p>",
            "link": {
              "src": "https://orsted.com/da/our-business/bioenergy/electricity-and-heat-production",
              "target": "_blank",
              "text": "L\u00e6s mere om H.C. \u00d8rstedv\u00e6rket"
            },
            "posX": "916",
            "posY": "353",
            "backgroundColor": "green",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "ROCKWOOL",
            "title": "Rockwool Varmepumpe",
            "text": "",
            "link": null,
            "posX": "380",
            "posY": "388",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "ROSVAR",
            "title": "Roskilde Renseanl\u00e6g varmepumpe",
            "text": "",
            "link": null,
            "posX": "130",
            "posY": "390",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "SJAELLANDVARME",
            "title": "Sj\u00e6llandsbroens varmepumpe",
            "text": "",
            "link": null,
            "posX": "960",
            "posY": "420",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "SOLROEDBIO",
            "title": "Solr\u00f8d biogas",
            "text": "",
            "link": null,
            "posX": "450",
            "posY": "580",
            "backgroundColor": "#088484",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "TAARNBY",
            "title": "T\u00e5rnby Varmepumpe",
            "text": "",
            "link": null,
            "posX": "1080",
            "posY": "500",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "TGADE",
            "title": "Tiegtensgade varmepumpe",
            "text": "",
            "link": null,
            "posX": "955",
            "posY": "275",
            "backgroundColor": "#D9CA48",
            "borderColor": "",
            "type": "small",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "VAMAGER",
            "title": "Varmeakkumulator ved Amagerv\u00e6rket",
            "text": "<p>Varmeakkumulatoren p\u00e5 Amagerv\u00e6rket kan indeholde 24.000 kubikmeter vand, hvilket svarer til en lagerkapacitet p\u00e5 1.000 MWh. Varmeakkumulatoren kan aflade/oplade op til 300 MJ/s i op til tre timer. Dvs. at lageret kan t\u00f8mmes og fyldes flere gange i d\u00f8gnet.</p>",
            "link": null,
            "posX": "1029",
            "posY": "310",
            "backgroundColor": "brown",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "VAVEDOERE",
            "title": "Varmeakkumulatorer ved Aved\u00f8rev\u00e6rket",
            "text": "<p>Aved\u00f8rev\u00e6rket\u00a0har to varmeakkumulatorer, der hver kan indeholde 22.000 kubikmeter vand. Akkumulatorerne har en samlet kapacitet p\u00e5 2.200 MWh og kan samlet oplade eller aflade med op til 330 MJ/s i ca. 7 timer. Dvs. at lageret kan t\u00f8mmes og fyldes flere gange i d\u00f8gnet.</p>",
            "link": null,
            "posX": "770",
            "posY": "497",
            "backgroundColor": "brown",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          },
          {
            "key": "VF",
            "title": "Vestforbr\u00e6nding",
            "text": "<p>Vestforbr\u00e6nding leverer fjernvarme til egne forsyningsomr\u00e5der i Ballerup, Fures\u00f8, Gladsaxe, Herlev og Lyngby-Taarb\u00e6k kommuner.\nDen resterende varme kan Vestforbr\u00e6nding levere til hhv. VEKS' og CTR's transmissionsnet. </p>\n<p>P\u00e5 kortet kan du se om Vestforbr\u00e6nding lige nu leverer varme til CTR og/eller VEKS.\n</p>\n<p>Vestforbr\u00e6nding best\u00e5r af to ovnlinjer. Hver ovn har egen kedel og turbine. Den samlede fjernvarmekapacitet er 143 MJ/s.</p>",
            "link": {
              "src": "https://www.vestfor.dk/",
              "target": "_blank",
              "text": "L\u00e6s mere om Vestforbr\u00e6nding"
            },
            "posX": "675",
            "posY": "199",
            "backgroundColor": "blue",
            "borderColor": "",
            "type": "",
            "showOnGraph": false,
            "showOnGraphLegend": false
          }
        ]
        """;
}
