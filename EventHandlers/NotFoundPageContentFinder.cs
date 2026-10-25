using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Routing;
using Umbraco.Cms.Core.Services.Navigation;
using Umbraco.Extensions;

namespace Varmelast.Umbraco.EventHandlers;

// Routes any URL nothing else resolves to the site's notFoundPage node instead of Umbraco's generic
// default 404. Registered as the content last-chance finder (SiteStructureComposer's
// builder.SetContentLastChanceFinder) - Umbraco only calls this once every earlier finder in the
// pipeline has already failed, and whatever it hands back still goes through normal template
// resolution afterward (the node's own default template, set by SiteStructureBootstrapper), so
// nothing here needs to pick a view itself.
//
// Theme-agnostic: works for whichever homePage has a notFoundPage child. A site with none configured
// falls through to Umbraco's own default 404, exactly as before.
public class NotFoundPageContentFinder : IContentLastChanceFinder
{
    private readonly IPublishedContentCache _contentCache;
    private readonly IDocumentNavigationQueryService _navigationQueryService;

    public NotFoundPageContentFinder(
        IPublishedContentCache contentCache,
        IDocumentNavigationQueryService navigationQueryService)
    {
        _contentCache = contentCache;
        _navigationQueryService = navigationQueryService;
    }

    public Task<bool> TryFindContent(IPublishedRequestBuilder request)
    {
        if (!_navigationQueryService.TryGetRootKeys(out var rootKeys))
        {
            return Task.FromResult(false);
        }

        foreach (var rootKey in rootKeys)
        {
            var root = _contentCache.GetById(rootKey);
            if (root is null)
            {
                continue;
            }

            // The home page is siteRoot's direct homePage child, EXCEPT when the site's home page IS
            // the root node - a shape some installs use.
            var homePage = root.ContentType.Alias == "homePage"
                ? root
                : root.Children().FirstOrDefault(c => c.ContentType.Alias == "homePage");

            var notFoundPage = homePage?.Children().FirstOrDefault(c => c.ContentType.Alias == "notFoundPage");

            if (notFoundPage is not null)
            {
                request.SetPublishedContent(notFoundPage);
                request.SetIs404();
                return Task.FromResult(true);
            }
        }

        return Task.FromResult(false);
    }
}
