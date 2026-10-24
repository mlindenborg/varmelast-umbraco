using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Extensions;

namespace Varmelast.Umbraco.Extensions;

// Request-side helpers over IPublishedContent, using the v18 method form (content.Parent(),
// content.Children()) rather than the removed property syntax (docs/umbraco-scaffolding.md §12).
public static class PublishedContentExtensions
{
    // Types that are never worth indexing, even before the Meta Robots field existed - the final
    // fallback so a page nobody has touched the Meta tab on still gets a sane default.
    // notFoundPage arrives with VU-3; an alias that has no matching content type simply never
    // matches, so listing it now is harmless and needs no later edit.
    private static readonly string[] NoIndexAliases = ["notFoundPage"];

    /// <summary>
    /// Resolves the "Meta Robots" dropdown (Meta Data tab, SiteStructureBootstrapper) for rendering.
    /// "Inherit" (the default) walks up to the nearest ancestor - or self - with an explicit value; if
    /// every ancestor up to the root is "Inherit" too, falls back to noindex for the aliases above,
    /// otherwise null (render no robots tag at all, which is the right signal for an indexable page).
    /// </summary>
    public static string? EffectiveMetaRobots(this IPublishedContent content)
    {
        for (IPublishedContent? node = content; node is not null; node = node.Parent())
        {
            string? value = node.Value<string>("metaRobots");
            if (!string.IsNullOrWhiteSpace(value) && value != "Inherit")
            {
                return value;
            }
        }

        return NoIndexAliases.Contains(content.ContentType.Alias) ? "noindex, follow" : null;
    }

    /// <summary>
    /// The site's one true home page - the homePage-typed direct child of the Site Root, regardless of
    /// where in the tree this is called from. homePage doubles as the generic nested-page type (it is
    /// allowed as a child of itself), so AncestorOrSelf("homePage") would happily match a nested page
    /// and report it as the site's home. Site Root is always level 1, so its homePage child is always
    /// level 2.
    /// </summary>
    public static IPublishedContent? SiteHomePage(this IPublishedContent content) =>
        content.AncestorOrSelf("siteRoot")?.Children()?
            .FirstOrDefault(c => c.ContentType.Alias == "homePage");
}
