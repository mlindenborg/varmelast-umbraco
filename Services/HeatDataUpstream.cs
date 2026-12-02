using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Varmelast.Umbraco.Services;

// Calls the heat-data API that actually holds the live sensor readings
// (Varmelast.HeatData.Api - source in pintle-varmelast-heat-data, deployed build in the webapi
// folder). This is the "live" half of /api/v1/heatdata: the editor-owned half (objects, legend)
// comes from Umbraco content and is merged in HeatDataController.
//
// Everything in here is deliberately unable to throw. A reader's page must not 500 because a
// third-party API is down, slow or unconfigured - the app renders nothing useful from an error
// page, whereas a degraded-but-valid body still puts the map and the panels on screen. So a
// failure is a null result plus a log line, and the caller falls back to an empty body.
//
// The API key never comes from code or from content. It is configuration (appsettings.Local.json,
// git-ignored), which is where this project keeps its other secrets - AGENTS.md's rule, and the
// reason a key written into a content property would be visible to every backoffice user.
//
// The key is optional, because this class serves two upstreams that differ only on that point: the
// live-data API wants one, and the lasso prognosis API wants none. An upstream without a key is
// therefore "configured" as soon as it has a base URL, and sends no Authorization header.
public sealed class HeatDataUpstream
{
    // Short, because this runs on a page request: a visitor waiting on the header's live-data
    // numbers is already told they are 90 minutes old, so another few seconds buys nothing.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<HeatDataUpstream> _logger;
    private readonly string _apiKey;

    public HeatDataUpstream(
        IHttpClientFactory httpClientFactory,
        ILogger<HeatDataUpstream> logger,
        IConfiguration configuration)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;

        // Empty by default in the tracked appsettings.json, real value in the git-ignored local one.
        _apiKey = configuration["HeatData:ApiKey"] ?? string.Empty;
    }

    public bool IsConfigured(string baseUrl) => !string.IsNullOrWhiteSpace(baseUrl);

    // GET {baseUrl}/{first path that answers}?{query}, returning the parsed body or null on any failure.
    //
    // The paths are tried in order, because the two things that can serve as "the upstream" name
    // their routes differently:
    //
    //   - the heat-data API itself (Varmelast.HeatData.Api) uses api/v1/heatData,
    //     api/v1/historicalHeatData, api/v1/revisionplan;
    //   - the live site, which is what a dev install points at until the API's own address is
    //     supplied, serves the APP's paths: api/v1/heatdata/historical,
    //     api/v1/heatdata/revisionplan.
    //
    // shortcut: two route spellings per call, tried in order, because no one has given us the
    // deployed API's base URL. Once the real upstream is configured (and this server's IP is
    // whitelisted on it), the first spelling always answers and the second never runs.
    public async Task<JsonElement?> GetAsync(string baseUrl, string[] upstreamPaths, string? query, CancellationToken cancellationToken)
    {
        if (!IsConfigured(baseUrl))
        {
            // Not an error: a site that has not been given the upstream yet must still serve a
            // valid body. Say so once, quietly, rather than logging per request.
            _logger.LogDebug("Heat-data upstream is not configured; serving a degraded body.");
            return null;
        }

        try
        {
            using var httpClient = _httpClientFactory.CreateClient();
            httpClient.BaseAddress = new Uri(baseUrl.TrimEnd('/') + '/');
            httpClient.Timeout = Timeout;

            // The upstream that has a key accepts it either as a query parameter or as this header; the
            // header is the better of the two because a query string lands in access logs. The lasso
            // prognosis API takes no key at all, so the header is only sent when there is one.
            if (!string.IsNullOrWhiteSpace(_apiKey))
            {
                httpClient.DefaultRequestHeaders.Add("Authorization", "ApiKey " + _apiKey);
            }

            foreach (string upstreamPath in upstreamPaths)
            {
                string url = upstreamPath + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query);
                using HttpResponseMessage response = await httpClient.GetAsync(url, cancellationToken);

                // 404 means "that is not this deployment's route for this" - so the next spelling
                // is tried before giving up. Anything else non-success is a real answer about the
                // upstream's state and stops the loop.
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound && upstreamPath != upstreamPaths[^1])
                {
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    // 403 is the one worth naming explicitly: it almost always means the calling
                    // server's IP is not in the upstream's whitelist, which is an infrastructure fix
                    // on another system, not a code bug. Logging it as such saves the next person an
                    // hour of debugging a 403 that is not about the key.
                    _logger.LogWarning(
                        "Heat-data upstream returned {Status} for {Path}. A 403 usually means this server's IP is not whitelisted on the upstream.",
                        (int)response.StatusCode, upstreamPath);
                    return null;
                }

                await using System.IO.Stream stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using JsonDocument document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                return document.RootElement.Clone();
            }

            return null;
        }
        catch (Exception exception)
        {
            // TaskCanceledException from the timeout lands here too, so the log says which.
            _logger.LogWarning(exception, "Heat-data upstream call to {Paths} failed; serving a degraded body.", string.Join(", ", upstreamPaths));
            return null;
        }
    }
}