using Microsoft.AspNetCore.Mvc;
using Varmelast.Umbraco.Routing;

namespace Varmelast.Umbraco.Controllers;

// Sets the language cookie and sends the visitor to the home page. A plain <a href> cannot write a
// cookie - the response has to be written server-side - so the header's EN/DA links point here rather
// than at a language-specific URL, which is what lets the site switch culture without a
// culture-prefixed route.
//
// The target is always the home page, not the page the visitor was on. That is what the live site
// does: its language links resolve to the home page in that language, so switching language is also
// switching to the front page rather than carrying on through a tree whose other pages may not have
// a version in the language being switched to.
public class LanguageController : Controller
{
    [HttpGet("/language/{code}")]
    public IActionResult Set(string code)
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

        return LocalRedirect("/");
    }
}