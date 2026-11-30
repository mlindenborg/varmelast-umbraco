using System.Globalization;
using Microsoft.AspNetCore.Http;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Services.Navigation;
using Umbraco.Extensions;

namespace Varmelast.Umbraco.Routing;

// Runs before every other finder in the pipeline, and does the two jobs the live site's language
// cookie needs done on the way IN:
//
//   1. reads varmelast_dk#lang and sets the request's culture from it, so the rendered content is
//      the version the visitor last picked. Everything downstream - the content cache lookup, the
//      dictionary, the template - reads the request's culture, so this is the whole mechanism.
//   2. resolves "/" to the site's home page, so the root URL is the home page rather than a redirect
//      to /home, and 301s /home back to "/" so there is only one URL for it.
//
// Returning false hands the request to the next finder in the pipeline with the culture already set,
// which is what every other path needs; returning true means this finder resolved the content itself
// and nothing downstream runs.
//
// Registered first in SiteStructureComposer - it has to win over Umbraco's own UrlProvider finder,
// which would otherwise resolve "/" to the siteRoot node and run its redirect view.
public class LanguageContentFinder : IContentFinder
{
    private readonly IPublishedContentCache _contentCache;
    private readonly IDocumentNavigationQueryService _navigationQueryService;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public LanguageContentFinder(
        IPublishedContentCache contentCache,
        IDocumentNavigationQueryService navigationQueryService,
        IHttpContextAccessor httpContextAccessor)
    {
        _contentCache = contentCache;
        _navigationQueryService = navigationQueryService;
        _httpContextAccessor = httpContextAccessor;
    }

    public Task<bool> TryFindContent(IPublishedRequestBuilder request)
    {
        HttpContext? http = _httpContextAccessor.HttpContext;
        if (http is null)
        {
            return Task.FromResult(false);
        }

        // The culture choice survives a redirect, so the redirect below cannot drop it. SetCulture takes the
        // culture NAME (the ISO code the language is seeded with), not the CultureInfo itself.
        request.SetCulture(LanguageCookie.ToCulture(http.Request.Cookies[LanguageCookie.Name]).Name);

        // Only the bare root and the /home alias are handled here; everything else is a normal URL.
        string? path = http.Request.Path.Value;

        if (string.IsNullOrEmpty(path) || path == "/")
        {
            return Task.FromResult(FindHomePage(request));
        }

        if (path.TrimEnd('/').Equals("/home", StringComparison.OrdinalIgnoreCase))
        {
            // 301 rather than a serve: two URLs for one page is the duplicate-content problem the
            // live site does not have, and "/" is the one the live site uses.
            request.SetRedirectPermanent("/");
            return Task.FromResult(true);
        }

        // Let the next finder resolve the path, with the culture already set above.
        return Task.FromResult(false);
    }

    // homePage is siteRoot's direct child, EXCEPT when the site's home page is the root node itself -
    // the same shape NotFoundPageContentFinder already handles.
    private bool FindHomePage(IPublishedRequestBuilder request)
    {
        if (!_navigationQueryService.TryGetRootKeys(out var rootKeys))
        {
            return false;
        }

        foreach (Guid rootKey in rootKeys)
        {
            IPublishedContent? root = _contentCache.GetById(rootKey);
            if (root is null)
            {
                continue;
            }

            IPublishedContent? homePage = root.ContentType.Alias == "homePage"
                ? root
                : root.Children().FirstOrDefault(c => c.ContentType.Alias == "homePage");

            if (homePage is not null)
            {
                request.SetPublishedContent(homePage);
                return true;
            }
        }

        return false;
    }
}