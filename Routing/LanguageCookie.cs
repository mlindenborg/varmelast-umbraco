using System.Globalization;

namespace Varmelast.Umbraco.Routing;

// The live site's language cookie: varmelast_dk#lang, a session cookie holding the editor's choice of
// language. The EN/DA links in the header write it and the content finder reads it back, so a language
// switch is a cookie write rather than a different URL - which is why the live site can switch culture
// without a culture-prefixed route.
//
// The cookie holds the short code the live site uses ("en" / "da"), not the full ISO code the CMS
// languages are seeded with ("en-US" / "da"), so the mapping lives here rather than being assumed to
// be the identity.
public static class LanguageCookie
{
    public const string Name = "varmelast_dk#lang";

    // Danish is the site's default language (VU-6), so an absent or unrecognised cookie is Danish
    // rather than an error - a visitor who never clicks EN simply stays where they were.
    public const string DefaultCode = "da";

    public static CultureInfo ToCulture(string? code) =>
        (code?.Trim().ToLowerInvariant()) switch
        {
            "en" => new CultureInfo("en-US"),
            "da" => new CultureInfo("da"),
            _ => new CultureInfo(DefaultCode),
        };

    // The reverse, for a link that needs to know which code the current culture is.
    public static string ToCode(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName.Equals("en", StringComparison.OrdinalIgnoreCase) ? "en" : "da";
}