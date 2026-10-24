using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Razor;

namespace Varmelast.Umbraco.Routing;

// Every theme (Views/Themes/<Name>/) gets its own header/nav/footer layout and its own
// Components subfolder. Umbraco's own view resolution only knows about Views/{alias}.cshtml
// and Views/Partials/{name}.cshtml, so without this, moving views into per-theme folders would
// 404 both the top-level templates (shopFolderGallery.cshtml) and the component partials
// (Html.PartialAsync("Components/_HeroComponent", ...)) call sites don't need to change - {0}
// gets the full relative name substituted either way, so "Components/_HeroComponent" resolves
// to Views/Themes/<Name>/Components/_HeroComponent.cshtml automatically.
//
// Theme folders are discovered once at startup, not hardcoded - a deploy that only ships one
// theme's folder just won't have that theme's search path, which is the whole point: which
// themes exist in Views/Themes/ is what "a container with only the selected themes" means.
public class ThemeViewLocationExpander : IViewLocationExpander
{
    private readonly string[] _themeViewLocations;

    public ThemeViewLocationExpander(IWebHostEnvironment environment)
    {
        var themesRoot = Path.Combine(environment.ContentRootPath, "Views", "Themes");
        _themeViewLocations = Directory.Exists(themesRoot)
            ? Directory.GetDirectories(themesRoot)
                .Select(dir => $"/Views/Themes/{Path.GetFileName(dir)}/{{0}}.cshtml")
                .ToArray()
            : Array.Empty<string>();
    }

    public void PopulateValues(ViewLocationExpanderContext context)
    {
    }

    public IEnumerable<string> ExpandViewLocations(ViewLocationExpanderContext context, IEnumerable<string> viewLocations) =>
        _themeViewLocations.Concat(viewLocations);
}
