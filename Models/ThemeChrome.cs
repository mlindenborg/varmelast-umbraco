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
}
