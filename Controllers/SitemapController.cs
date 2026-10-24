using System;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core;

namespace Varmelast.Umbraco.Controllers;

/// <summary>
/// Generates a dynamic sitemap.xml for the Umbraco site (VU-4).
/// Only includes pages (not components embedded on multiple pages with no single canonical URL).
/// Route: /sitemap (not /sitemap.xml)
/// </summary>
[ApiController]
[Route("sitemap")]
public class SitemapController : ControllerBase
{
    private readonly ILogger<SitemapController> _logger;

    public SitemapController(ILogger<SitemapController> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Returns the sitemap XML for the Umbraco site.
    /// </summary>
    [HttpGet]
    public IActionResult Get()
    {
        _logger.LogInformation("Generating sitemap");

        try
        {
            // Build a basic sitemap with just the home page URL
            // This can be enhanced later to crawl all published content using v18 APIs
            var sitemap = BuildSitemap();

            return Content(sitemap, "application/xml");
        }
        catch (System.Exception ex)
        {
            _logger.LogError(ex, "Error generating sitemap");
            return BadRequest("Error generating sitemap");
        }
    }

    /// <summary>
    /// Builds a basic sitemap XML with the home page URL.
    /// Uses XNamespace to avoid namespace prefix conflicts.
    /// </summary>
    private string BuildSitemap()
    {
        // Use XNamespace to properly handle the sitemap namespace
        var sitemapNs = "http://www.sitemaps.org/schemas/sitemap/0.9";

        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement(
                XName.Get("urlset", sitemapNs),
                new XElement(
                    XName.Get("url", sitemapNs),
                    new XElement(XName.Get("loc", sitemapNs), "/home"),
                    new XElement(XName.Get("lastmod", sitemapNs), DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"))
                )
            )
        );

        return doc.ToString();
    }
}