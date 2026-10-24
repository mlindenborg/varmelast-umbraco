using Microsoft.AspNetCore.Hosting;

namespace Varmelast.Umbraco.Routing;

public static class ThemeFolders
{
    /*
      Theme selection IS folder presence - there is no config flag for it (CLAUDE.md, "Theme &
      Module Selection"), so "did the customer pick this theme" and "does Views/Themes/<X>/ exist in
      this deployment" are the same question. Same check ThemeViewLocationExpander does at startup
      when it builds the Razor search paths.

      One copy. This lived as a byte-identical private method in eight classes, four of which
      carried a comment pointing at one of the other seven to explain that they were the same - the
      duplication was already understood, just not removed. An extension on IWebHostEnvironment
      rather than a static taking one, so call sites stay as short as the private methods were.
    */
    public static bool ThemeExists(this IWebHostEnvironment environment, string themeFolderName) =>
        Directory.Exists(Path.Combine(environment.ContentRootPath, "Views", "Themes", themeFolderName));
}
