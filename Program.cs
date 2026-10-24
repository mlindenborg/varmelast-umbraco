
WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

#if DEBUG
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
#endif

builder.CreateUmbracoBuilder()
    .AddBackOffice()
    .AddWebsite()
    .AddComposers()
    .Build();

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
