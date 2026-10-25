using System.Globalization;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Services.Navigation;
using Umbraco.Cms.Core.Web;
using Umbraco.Extensions;
using Varmelast.Umbraco.Extensions;

namespace Varmelast.Umbraco.Controllers;

// Dynamic /sitemap.xml - built per request off Umbraco's published content cache, so a publish,
// unpublish or delete is reflected on the next request with no cache-invalidation wiring (the
// published cache IS the invalidation mechanism).
[ApiController]
[Route("sitemap.xml")]
public class SitemapController : ControllerBase
{
    private readonly IUmbracoContextFactory _umbracoContextFactory;
    private readonly IPublishedContentCache _contentCache;
    private readonly IDocumentNavigationQueryService _navigationQueryService;

    public SitemapController(
        IUmbracoContextFactory umbracoContextFactory,
        IPublishedContentCache contentCache,
        IDocumentNavigationQueryService navigationQueryService)
    {
        _umbracoContextFactory = umbracoContextFactory;
        _contentCache = contentCache;
        _navigationQueryService = navigationQueryService;
    }

    [HttpGet]
    public IActionResult Get()
    {
        // node.Url() needs a live UmbracoContext to resolve routes. This endpoint sits outside
        // Umbraco's content-routed request pipeline (a plain attribute-routed controller), so one
        // is not already on the HttpContext the way it would be for a themed page view.
        using UmbracoContextReference _ = _umbracoContextFactory.EnsureUmbracoContext();

        if (!_navigationQueryService.TryGetRootKeys(out var rootKeys))
        {
            return Content(EmptySitemap(), "application/xml", System.Text.Encoding.UTF8);
        }

        List<(string Url, DateTime LastMod, double Priority)> entries = new();

        foreach (var rootKey in rootKeys)
        {
            if (_contentCache.GetById(rootKey) is { } root)
            {
                CollectEntries(root, entries);
            }
        }

        // A non-absolute <loc> invalidates the WHOLE document, not just the one entry, so
        // unparseable URLs go unconditionally. Url() returns Umbraco's "#" sentinel when no
        // provider can build a route, which is the same failure in disguise.
        entries.RemoveAll(e => !Uri.TryCreate(e.Url, UriKind.Absolute, out var _parsed));

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var xml = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(ns + "urlset",
                entries.Select(e =>
                    new XElement(ns + "url",
                        new XElement(ns + "loc", e.Url),
                        new XElement(ns + "lastmod", e.LastMod.ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture)),
                        new XElement(ns + "changefreq", "daily"),
                        new XElement(ns + "priority", e.Priority.ToString("0.0", CultureInfo.InvariantCulture))))));

        return Content(xml.ToString(), "application/xml", System.Text.Encoding.UTF8);
    }

    // Allowlist, not denylist - the tree also holds nodes that are never a page in their own right
    // (the pageComponentsFolder / globalComponentsFolder the bootstrapper seeds), and a sitemap is
    // a deliberate "these are the pages worth a crawler's time" statement. TemplateId can't tell
    // them apart either: the bootstrapper gives those types a real template too.
    private static readonly HashSet<string> SitemapEligibleAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "homePage",
    };

    // Traditional-hierarchy priority from tree depth rather than a hand-maintained list: home page
    // = 1.0, each level down drops 0.2, floored at 0.2. Self-adapting, so a new page type added
    // later needs no sitemap change. siteRoot occupies Level 1, so Level - 1 is the homePage's
    // own depth 1.
    private static double PriorityForDepth(int depth) => Math.Max(1.0 - (depth - 1) * 0.2, 0.2);

    private static void CollectEntries(IPublishedContent node, List<(string Url, DateTime LastMod, double Priority)> entries)
    {
        // A node an editor marked noindex - or that inherits one - is deliberately excluded rather
        // than listed and then ignored: listing it asks crawlers to fetch a page you told them not
        // to index. Same resolution the layout uses.
        var robots = node.EffectiveMetaRobots();
        bool isIndexable = robots is null || !robots.Contains("noindex");

        if (SitemapEligibleAliases.Contains(node.ContentType.Alias) && node.IsVisible() && isIndexable)
        {
            // UrlMode.Absolute, never a request-derived base concatenated onto node.Url(): node.Url()
            // already returns an ABSOLUTE url once the content cache holds more than one site root,
            // and concatenation produced "http://hosthttps://host/path".
            var url = node.Url(mode: UrlMode.Absolute);

            if (!string.IsNullOrEmpty(url) && url != "#")
            {
                entries.Add((url, node.UpdateDate, PriorityForDepth(node.Level - 1)));
            }
        }

        foreach (var child in node.Children())
        {
            CollectEntries(child, entries);
        }
    }

    private static string EmptySitemap()
    {
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        return new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XElement(ns + "urlset")).ToString();
    }
}
