using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Models;

using Umbraco.Cms.Core.Models.PublishedContent;
using Umbraco.Cms.Core.PublishedCache;
using Umbraco.Cms.Core.Services;

namespace Varmelast.Umbraco.Routing;

// Sitecore served every media file from /-/media/...; Umbraco serves them from /media/... (VU-50).
// Old links, search-engine image results, other sites' embeds and the src attributes already sitting
// in migrated rich text all still point at the old shape, so this keeps them working.
//
// A 301 rather than a proxy: the image really does live at the new URL, and one redirect is cheaper
// than streaming every byte through this site for the rest of the site's life. 301 not 302 because
// the old URL is not coming back - search engines should consolidate on the new one.
//
// Unknown paths fall through to the next middleware, which ends at the site's own 404 page: there is
// no 404 body to write here, because a made-up media path and a made-up content path should 404 the
// same way.
public static class SitecoreMediaRedirect
{
    private const string Prefix = "/-/media/";

    public static IApplicationBuilder UseSitecoreMediaRedirect(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            PathString path = context.Request.Path;

            if (!path.HasValue || !path.Value!.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                await next();
                return;
            }

            // What Sitecore's path pointed at: the folder path plus the file name, e.g.
            // /-/media/varmelast/fotos/ctr/ubaaden-web.jpg -> varmelast/fotos/ctr/ubaaden-web.jpg.
            string relative = path.Value![Prefix.Length..].Trim('/');

            if (relative.Length == 0)
            {
                await next();
                return;
            }

            IMedia? media = FindBySitecorePath(context.RequestServices.GetRequiredService<IMediaService>(), relative);

            if (media is null)
            {
                await next();
                return;
            }

            // Umbraco's own image sizing. w and h are Sitecore's parameters for the same idea, so they
            // are translated rather than dropped - a 770x309 link keeps meaning 770x309. Everything
            // else Sitecore attached, hash above all, is dropped: Umbraco signs its own images, and
            // forwarding an unknown parameter into its image processor is how a request becomes a 500.
            //
            // The target is the media item's own src - the /media/<short-id>/<name>.<ext> Umbraco
            // wrote when the file was uploaded, which is the same base the callouts and the header
            // image already serve their crops from. Resolved that way rather than through
            // IPublishedContent.Url() because this middleware runs before UseUmbraco(), where no
            // UmbracoContext exists yet and Url() throws "Wasn't able to get an UmbracoContext".
            // Umbraco's own image sizing. w and h are Sitecore's parameters for the same idea, so they
            // are translated rather than dropped - a 770x309 link keeps meaning 770x309.
            //
            // The target is built through the media item's own crop URL rather than by appending
            // ?width=&height= to the raw src: Umbraco signs its media URLs, and an unsigned
            // ?width=&height= is answered with a 400 rather than a resized image. GetCropUrl
            // produces the same signed form the callouts and the header image already render.
            //
            // Resolved from the media item's stored src rather than through IPublishedContent.Url()
            // because this middleware runs before UseUmbraco(), where no UmbracoContext exists yet
            // and Url() throws "Wasn't able to get an UmbracoContext".
            IPublishedMediaCache publishedMediaCache = context.RequestServices.GetRequiredService<IPublishedMediaCache>();
            IPublishedContent? published = publishedMediaCache.GetById(media.Key);
            MediaWithCrops? withCrops = published as MediaWithCrops;

            string? plain = SrcOf(media.GetValue<string>(Constants.Conventions.Media.File));
            if (plain is null)
            {
                await next();
                return;
            }

            IQueryCollection query = context.Request.Query;
            string? target = plain;

            if (TrySize(query["w"], query["h"], out int width, out int height) && withCrops is not null)
            {
                target = withCrops.GetCropUrl(width: width, height: height);
            }

            if (target is null)
            {
                await next();
                return;
            }

            context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
            context.Response.Headers.Location = target;
        });
    }

    // Walks the media tree by NAME, case-insensitively, because the old links were written against
    // Sitecore's casing and a redirect that only matched one casing would 404 on the rest.
    //
    private static IMedia? FindBySitecorePath(IMediaService mediaService, string relativePath)
    {
        string[] segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        IMedia? byPath = FindByExactPath(mediaService, segments);
        if (byPath is not null)
        {
            return byPath;
        }

        // The Sitecore folders are not there yet - fall back to the file name anywhere in the library.
        return AllMedia(mediaService).FirstOrDefault(m => MatchesFileName(m, segments[^1]));
    }

    private static IMedia? FindByExactPath(IMediaService mediaService, string[] segments)
    {
        IEnumerable<IMedia> level = mediaService.GetRootMedia();

        for (int i = 0; i < segments.Length; i++)
        {
            bool isLast = i == segments.Length - 1;
            IMedia? match = level.FirstOrDefault(m =>
                m is not null
                && (isLast
                    ? MatchesFileName(m, segments[i])
                    : string.Equals(m.Name, segments[i], StringComparison.OrdinalIgnoreCase)));

            if (match is null)
            {
                return null;
            }

            if (isLast)
            {
                return match;
            }

            level = mediaService.GetPagedChildren(match.Id, 0, 100, out _);
        }

        return null;
    }

    private static IEnumerable<IMedia> AllMedia(IMediaService mediaService)
    {
        foreach (IMedia root in mediaService.GetRootMedia())
        {
            yield return root;
            foreach (IMedia item in mediaService.GetPagedDescendants(root.Id, 0, 500, out _))
            {
                yield return item;
            }
        }
    }

    // The last segment is a FILE NAME, where the tree node's name usually has neither the extension nor
    // the separator style Sitecore used ("Ubaaden Web", not "ubaaden-web.jpg"), so three forms are
    // tried: the exact file name, the name without the extension, and finally both with every
    // non-alphanumeric character dropped. The third is what actually matches most of them, and it is
    // safe here because a media filename that differs only in separators from the Sitecore path is
    // the image that path pointed at.
    public static bool MatchesFileName(IMedia media, string fileName)
    {
        string wanted = fileName.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1];

        if (string.Equals(media.Name, wanted, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string? have = FileNameOf(media.GetValue<string>(Constants.Conventions.Media.File));

        if (have is null)
        {
            return false;
        }

        return have.Equals(wanted, StringComparison.OrdinalIgnoreCase)
            || Path.GetFileNameWithoutExtension(have).Equals(Path.GetFileNameWithoutExtension(wanted), StringComparison.OrdinalIgnoreCase)
            || Normalise(have) == Normalise(wanted);
    }

    // Umbraco 12+ stores the file upload as JSON, {"focalPoint":...,"src":"/media/<id>/<name>.<ext>"},
    // so the URL is inside the src member rather than being the value itself.
    private static string? SrcOf(string? file)
    {
        if (string.IsNullOrEmpty(file))
        {
            return null;
        }

        Match src = Regex.Match(file, "\"src\"\\s*:\\s*\"(?<src>[^\"]+)\"");
        if (src.Success)
        {
            return src.Groups["src"].Value;
        }

        // A plain path rather than the JSON form (some older uploads).
        return file.StartsWith('/') ? file : null;
    }

    private static string? FileNameOf(string? file) =>
        SrcOf(file) is { } src ? src.Split('/', StringSplitOptions.RemoveEmptyEntries)[^1] : null;

    private static string Normalise(string value) =>
        new string(value.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    // Umbraco's width/height parameters, built only from values that are really numbers. A Sitecore
    // URL with a junk w= is a 404-ish curiosity, not a reason to throw.
    private static bool TrySize(string? width, string? height, out int w, out int h)
    {
        bool hasWidth = int.TryParse(width, NumberStyles.Integer, CultureInfo.InvariantCulture, out w);
        bool hasHeight = int.TryParse(height, NumberStyles.Integer, CultureInfo.InvariantCulture, out h);

        return hasWidth && hasHeight;
    }
}