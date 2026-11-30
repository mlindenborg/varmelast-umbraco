using Microsoft.AspNetCore.Http;

namespace Varmelast.Umbraco.Models;

// The pure-string head/meta plumbing _VarmelastLayout.cshtml renders. Kept as a class rather than
// copied into the view for the same reason ContentTypeEnsure is shared: one copy of one rule, so it
// cannot drift from the Meta Data tab the bootstrapper creates.
//
// These helpers never re-read content - each layout resolves the values and the helpers only decide
// which one wins and how it is shaped. Fallback literals are the caller's, since fallbacks are a
// theme decision.
public static class ThemeChrome
{
    /// <summary>
    /// A plain scheme+host+path canonical build - no Umbraco absolute-URL provider plumbing needed.
    /// modelUrl is expected to come from IPublishedContent.Url() at the call site.
    /// </summary>
    public static string? CanonicalUrl(HttpRequest request, string? modelUrl)
        => string.IsNullOrWhiteSpace(modelUrl) ? null : $"{request.Scheme}://{request.Host}{modelUrl}";

    /// <summary>
    /// metaDescription > fallback. The site-level description is deliberately NOT a second source
    /// here: siteRoot has no description field yet, so a null fallback simply omits the tag instead
    /// of emitting an empty one.
    /// </summary>
    public static string? MetaDescription(string? metaDescription, string? fallback)
        => !string.IsNullOrWhiteSpace(metaDescription) ? metaDescription : fallback;

    /// <summary>
    /// The site-name prefix of the title tag. The literal only survives a blank siteName, so the tag
    /// is never empty.
    /// </summary>
    public static string SiteName(string? siteName, string fallbackLiteral)
        => !string.IsNullOrWhiteSpace(siteName) ? siteName : fallbackLiteral;

    /// <summary>
    /// "Meta Title" is real metadata (a <meta name="title"> tag), not visible page copy, so it must
    /// never render as ordinary on-page text. Auto-filled with the page's own node name when an
    /// editor leaves it blank.
    /// </summary>
    public static string EffectiveMetaTitle(string? metaTitle, string modelName)
        => !string.IsNullOrWhiteSpace(metaTitle) ? metaTitle : modelName;

    /// <summary>
    /// True when linkUrl is the current page or one of its ancestors, compared by URL path. The home
    /// link ("/") is active only on the home page itself - as the ancestor of every page it would
    /// otherwise underline everywhere. Query strings and fragments are ignored.
    /// </summary>
    public static bool IsActiveLink(string? currentUrl, string? linkUrl)
    {
        string? current = PathOf(currentUrl)?.TrimEnd('/');
        string? link = PathOf(linkUrl)?.TrimEnd('/');
        if (current is null || link is null)
        {
            return false;
        }

        if (link.Length == 0)
        {
            return current.Length == 0;
        }

        return current.Equals(link, StringComparison.OrdinalIgnoreCase)
            || current.StartsWith(link + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The two column spans a split-box child renders with, as HTML attribute fragments:
    /// data-span and data-span-medium. value is the editor's dropdown choice, stored the way
    /// Foundation names its own classes ("large-6 medium-6") so an editor recognises the vocabulary.
    /// Blank or unrecognised falls back to half/half, which is the shape most split boxes have.
    ///
    /// The live home page's quarter row is large-6 medium-12 / large-3 medium-6 / large-3 medium-6,
    /// which is why both axes are needed: the desktop span and the tablet span genuinely differ.
    /// </summary>
    public static (string? Large, string? Medium) SplitBoxColumnSpans(string? value)
    {
        // Half on both axes, which is the shape most split boxes have and what a child count of two
        // used to imply. Without a default, an unset choice falls through to the CSS's full-width
        // rule and a two-box row collapses to a single stack.
        const string defaultLarge = "6";
        const string defaultMedium = "6";

        if (string.IsNullOrWhiteSpace(value))
        {
            return (defaultLarge, defaultMedium);
        }

        string? large = null;
        string? medium = null;

        foreach (string part in value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("large-", StringComparison.OrdinalIgnoreCase))
            {
                large = part["large-".Length..];
            }
            else if (part.StartsWith("medium-", StringComparison.OrdinalIgnoreCase))
            {
                medium = part["medium-".Length..];
            }
        }

        // A trailing space in the stored value would otherwise produce "3 " and never match a
        // selector, silently dropping the column width to the CSS default.
        return (large?.Trim() ?? defaultLarge, medium?.Trim() ?? defaultMedium);
    }

    // A root-relative url is taken as it is (Uri would read "/x" as a file path on Linux); an absolute
    // one reduces to its path; anything else (mailto:, a bare word) has no path to compare.
    private static string? PathOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (url.StartsWith('/'))
        {
            return url.Split('?', '#')[0];
        }

        return Uri.TryCreate(url, UriKind.Absolute, out Uri? absolute) && absolute.Scheme.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? absolute.AbsolutePath
            : null;
    }
}
