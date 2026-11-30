using Microsoft.AspNetCore.Mvc;
using Varmelast.Umbraco.Routing;

namespace Varmelast.Umbraco.Controllers;

// Sets the language cookie and sends the visitor back where they were. A plain <a href> cannot write a
// cookie - the response has to be written server-side - so the header's EN/DA links point here rather
// than at a language-specific URL, which is what lets the live site switch culture without a
// culture-prefixed route.
//
// The redirect target comes from the caller (the referrer) rather than being guessed, so switching
// language keeps you on the page you were reading. LocalRedirect only allows local targets, so a
// forged absolute URL is refused rather than turned into an open redirect.
public class LanguageController : Controller
{
    [HttpGet("/language/{code}")]
    public IActionResult Set(string code, string? returnUrl)
    {
        var options = new CookieOptions
        {
            // The live cookie is a session cookie, so no Expires - it goes away with the browser
            // session and the visitor falls back to Danish, the site's default.
            IsEssential = true,
            HttpOnly = false,
            SameSite = SameSiteMode.Lax,
            Path = "/",
        };

        Response.Cookies.Append(LanguageCookie.Name, code, options);

        return LocalRedirect(string.IsNullOrWhiteSpace(returnUrl) ? "/" : returnUrl);
    }
}