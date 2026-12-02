using Varmelast.Umbraco.Routing;
using Varmelast.Umbraco.Services;


WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

#if DEBUG
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
#endif

builder.CreateUmbracoBuilder()
    .AddBackOffice()
    .AddWebsite()
    .AddComposers()
    .Build();

// The heat-data API's HTTP client and its upstream (VU-60). Typed clients are not used here: the
// upstream's base URL is a content setting rather than a fixed address, so the address has to be
// applied per call, which a typed client's BaseAddress would have baked in at startup.
builder.Services.AddHttpClient();
builder.Services.AddSingleton<HeatDataUpstream>();

// Registered after AddWebsite() (not before) so this expander's prepend runs last - Umbraco's own
// RazorViewEngineOptions configuration also prepends a "/Views/{0}.cshtml" convention path, and
// whichever Configure<RazorViewEngineOptions> callback runs LAST wins the front of the final list.
// Without it, themed views do not resolve at all: Umbraco's own view resolution only knows about
// Views/{alias}.cshtml and Views/Partials/{name}.cshtml, and neither
//   Layout = "~/Views/Themes/Varmelast/_VarmelastLayout.cshtml";
//   Html.PartialAsync("Components/_VarmelastComponentRenderer", components)
// would find its file. See docs/umbraco-scaffolding.md section 5.
builder.Services.Configure<Microsoft.AspNetCore.Mvc.Razor.RazorViewEngineOptions>(options =>
{
    options.ViewLocationExpanders.Add(new Varmelast.Umbraco.Routing.ThemeViewLocationExpander(builder.Environment));
});

WebApplication app = builder.Build();
// Trailing slashes are not generated any more (Umbraco:CMS:RequestHandler:AddTrailingSlash=false),
// but a URL that still carries one would serve the same page at two addresses. This redirects it to
// the slash-less form so there is exactly one URL per page (VU-41). 301 rather than 302: the
// slash-less URL is the canonical one and search engines should consolidate on it.
//
// Two guards, both deliberate:
//   Length > 1  "/" is left alone - Views/siteRoot.cshtml owns the / -> /home redirect, and
//               redirecting "/" to "" would break it.
//   /umbraco    the backoffice is not content, and rewriting it breaks the editor. The check is for
//               the segment, not a prefix, so a page like /umbraco-nyheder would still redirect.
// A static file never ends in a slash, so no extension guard is needed.
// Placed before UseUmbraco() so the redirect happens before the content router resolves the page.
app.Use(async (context, next) =>
{
    var path = context.Request.Path;
    if (!path.HasValue || path.Value.Length <= 1 || !path.Value.EndsWith('/'))
    {
        await next();
        return;
    }

    bool isBackOffice = path.Value.Equals("/umbraco", StringComparison.OrdinalIgnoreCase)
        || path.Value.StartsWith("/umbraco/", StringComparison.OrdinalIgnoreCase);
    if (isBackOffice)
    {
        await next();
        return;
    }

    context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
    context.Response.Headers.Location = path.Value.TrimEnd('/') + context.Request.QueryString.ToUriComponent();
});



// Sitecore media URLs (VU-50). Placed before UseUmbraco() so the redirect happens before the content
// router looks at the path, which it would not resolve and would send to the 404 finder.
app.UseSitecoreMediaRedirect();

await app.BootUmbracoAsync();


app.UseUmbraco()
    .WithMiddleware(u =>
    {
        u.UseBackOffice();
        u.UseWebsite();
    })
    .WithEndpoints(u =>
    {
        u.UseBackOfficeEndpoints();
        u.UseWebsiteEndpoints();
    });

await app.RunAsync();
