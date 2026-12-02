using System.Globalization;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.Navigation;
using Umbraco.Cms.Core.Web;
using Umbraco.Extensions;
using Varmelast.Umbraco.Extensions;
using Varmelast.Umbraco.Routing;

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
    private readonly IVariationContextAccessor _variationContextAccessor;

    public SitemapController(
        IUmbracoContextFactory umbracoContextFactory,
        IPublishedContentCache contentCache,
        IDocumentNavigationQueryService navigationQueryService,
        IVariationContextAccessor variationContextAccessor)
    {
        _umbracoContextFactory = umbracoContextFactory;
        _contentCache = contentCache;
        _navigationQueryService = navigationQueryService;
        _variationContextAccessor = variationContextAccessor;
    }

    [HttpGet]
    public IActionResult Get()
    {
        // node.Url() needs a live UmbracoContext to resolve routes. This endpoint sits outside
        // Umbraco's content-routed request pipeline (a plain attribute-routed controller), so one
        // is not already on the HttpContext the way it would be for a themed page view.
        using UmbracoContextReference _ = _umbracoContextFactory.EnsureUmbracoContext();

        // The request's culture has to be given to the published content cache, because nothing in
        // this pipeline has done it: LanguageContentFinder sets the culture on the ROUTED request's
        // builder, which a crawler or a user hitting /sitemap.xml directly never gets. Without it
        // the cache resolves in a culture-less context, and IPublishedContent.Children() - which is
        // culture-aware - then returns only the INVARIANT nodes, so the home page and everything
        // under it vanish and the sitemap comes back empty. Same cookie and same default as the
        // content finder, so the sitemap always reflects the language the site is serving.
        string culture = LanguageCookie.ToCulture(Request.Cookies[LanguageCookie.Name]).Name;
        _variationContextAccessor.VariationContext = new VariationContext(culture, null);

        if (!_navigationQueryService.TryGetRootKeys(out var rootKeys))
        {
            return Content(EmptySitemap(), "application/xml", System.Text.Encoding.UTF8);
        }

        List<(string Url, DateTime LastMod, double Priority)> entries = new();

        foreach (var rootKey in rootKeys)
        {
            if (_contentCache.GetById(rootKey) is { } root)
            {
                CollectEntries(root, entries, Request);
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
    // (the pageComponentsFolder / globalComponentsFolder the bootstrapper seeds, and every
    // varmelast*Component / *Item node an editor built), and a sitemap is a deliberate "these are
    // the pages worth a crawler's time" statement. TemplateId can't tell them apart either: the
    // bootstrapper gives the folder types a real template too.
    //
    // These three are the whole site: the home page, the section pages under it, and the article
    // pages under those. Adding a new page type means adding it here - which is the point of an
    // allowlist, so a new node type is never listed by accident.
    private static readonly HashSet<string> SitemapEligibleAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "homePage",
        "sectionPage",
        "varmelastArticlePage",
    };

    // Traditional-hierarchy priority from tree depth rather than a hand-maintained list: home page
    // = 1.0, each level down drops 0.2, floored at 0.2. Self-adapting, so a new page type added
    // later needs no sitemap change. siteRoot occupies Level 1, so Level - 1 is the homePage's
    // own depth 1.
    private static double PriorityForDepth(int depth) => Math.Max(1.0 - (depth - 1) * 0.2, 0.2);

    private static void CollectEntries(IPublishedContent node, List<(string Url, DateTime LastMod, double Priority)> entries, Microsoft.AspNetCore.Http.HttpRequest request)
    {
        // A node an editor marked noindex - or that inherits one - is deliberately excluded rather
        // than listed and then ignored: listing it asks crawlers to fetch a page you told them not
        // to index. Same resolution the layout uses.
        var robots = node.EffectiveMetaRobots();
        bool isIndexable = robots is null || !robots.Contains("noindex");

        if (SitemapEligibleAliases.Contains(node.ContentType.Alias) && node.IsVisible() && isIndexable)
        {
            // node.Url() returns a RELATIVE path in this single-site, no-domain install, so
            // ThemeChrome.CanonicalUrl does the scheme+host half - the same helper the layout's own
            // canonical link uses. It prefers UmbracoApplicationUrl when one is configured, which is
            // what the public host should be.
            string? relative = node.Url();

            // The site's home page is the one node whose public URL is not the one node.Url()
            // returns: LanguageContentFinder resolves "/" onto this node and 301s "/home" onto it,
            // so "/" is the URL to give a crawler and "/home" would be an alias that redirects.
            //
            // Section pages are left as-is even though they 301 to their first child: that redirect
            // is the section page template's choice, not a second address for the same node, and it
            // can change under the sitemap without the sitemap knowing. A crawler follows it.
            bool isHomePage = node.ContentType.Alias == "homePage"
                && node.AncestorOrSelf("siteRoot") is { } siteRoot
                && node.Parent()?.Id == siteRoot.Id;
            string path = isHomePage ? "/" : relative;

            string? url = string.IsNullOrWhiteSpace(path)
                ? null
                : Varmelast.Umbraco.Models.ThemeChrome.CanonicalUrl(request, path, Varmelast.Umbraco.Models.ThemeChrome.ApplicationUrl(request.HttpContext.RequestServices));

            if (!string.IsNullOrEmpty(url))
            {
                entries.Add((url, node.UpdateDate, PriorityForDepth(node.Level - 1)));
            }
        }

        foreach (var child in node.Children())
        {
            CollectEntries(child, entries, request);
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