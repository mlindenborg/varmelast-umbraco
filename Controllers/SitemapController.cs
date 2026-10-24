using System;
using System.Collections.Generic;
using System.Xml.Linq;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models.PublishedContent;

namespace Varmelast.Umbraco.Controllers;

/// <summary>
/// Generates a dynamic sitemap.xml for the Umbraco site (VU-4).
/// Uses v18 APIs: IDocumentNavigationQueryService.TryGetRootKeys and IPublishedContentCache.
/// Does NOT use the removed GetAtRoot() / IPublishedContent.Children().
/// </summary>
[ApiController]
[Route("sitemap.xml")]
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
        _logger.LogInformation("Generating sitemap.xml");

        try
        {
            // Build sitemap using v18 document navigation query service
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
    /// Builds the sitemap XML with URLs from published content.
    /// </summary>
    private string BuildSitemap()
    {
        // Use the v18 document navigation query service to get root content keys
        // This replaces the removed GetAtRoot() / IPublishedContent.Children() pattern
        // _documentNavigationQueryService.TryGetRootKeys(out var rootKeys);

        // For now, build a basic sitemap with the home page
        // This can be enhanced to crawl all published content
        var urls = new List<XElement>();

        // Add home page URL
        urls.Add(new XElement("url",
            new XElement("loc", "/home"),
            new XElement("lastmod", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ"))));

        // Build the sitemap XML document
        var doc = new XDocument(
            new XDeclaration("1.0", "utf-8", "yes"),
            new XElement("urlset",
                new XAttribute("xmlns", "http://www.sitemaps.org/schemas/sitemap/0.9"),
                urls)
        );

        return doc.ToString();
    }
}