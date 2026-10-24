using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace Varmelast.Umbraco.Controllers;

// /robots.txt - plain attribute-routed endpoint, returns robots disallow rules
// plus a Sitemap: line built from the current request host so it's correct
// without any per-tenant config.
[ApiController]
public class RobotsController : ControllerBase
{
    [HttpGet("robots.txt")]
    public IActionResult Get()
    {
        var sitemapUrl = $"{Request.Scheme}://{Request.Host}/sitemap.xml";

        var body = string.Join("\n",
            "User-agent: *",
            "Disallow: /umbraco/",
            "Disallow: /checkout",
            "Disallow: /cart",
            "Disallow: /api/",
            $"Sitemap: {sitemapUrl}",
            "");

        return Content(body, "text/plain", Encoding.UTF8);
    }
}