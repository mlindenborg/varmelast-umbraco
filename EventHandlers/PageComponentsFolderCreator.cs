using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.ContentPublishing;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Services;

namespace Varmelast.Umbraco.EventHandlers;

// Makes a published page structurally complete: its local "Components" folder AND a Meta Robots
// value. Runs on ContentPublishedNotification, so every creation path is covered (backoffice
// Create dialog, imports, a programmatic publish).
//
// The page-like alias list has to be maintained: every new page document type this project grows
// needs an entry here, or its pages get neither folder nor default. See
// docs/umbraco-scaffolding.md section 11.
public class PageComponentsFolderCreator : INotificationHandler<ContentPublishedNotification>
{
    // Content-type aliases, not template aliases - a page rendered through several theme templates
    // (homePage via homePageVarmelast.cshtml today, more themes later) needs exactly one entry,
    // keyed by its own content type alias.
    private static readonly HashSet<string> _pageAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "homePage",
        "varmelastArticlePage",
        // Since VU-3 made the 404 an article-shaped page carrying editor content, it gets the same
        // Components folder and "Inherit" stamp as the page type it borrows its shape from.
        "notFoundPage",
    };

    private const string ComponentsFolderAlias = "pageComponentsFolder";
    private const string ComponentsFolderName = "Components";

    private readonly IContentService _contentService;
    private readonly IContentTypeService _contentTypeService;
    private readonly IContentPublishingService _contentPublishingService;

    public PageComponentsFolderCreator(
        IContentService contentService,
        IContentTypeService contentTypeService,
        IContentPublishingService contentPublishingService)
    {
        _contentService = contentService;
        _contentTypeService = contentTypeService;
        _contentPublishingService = contentPublishingService;
    }

    public void Handle(ContentPublishedNotification notification)
    {
        foreach (IContent content in notification.PublishedEntities)
        {
            if (_pageAliases.Contains(content.ContentType.Alias))
            {
                EnsureFolder(content, ComponentsFolderAlias, ComponentsFolderName);
                EnsureMetaRobotsDefault(content);
            }
        }
    }

    // Umbraco 18 has no PropertyType.DefaultValue, so "Inherit" is stamped on the node rather than
    // declared on the content type. A blank ALREADY behaves as Inherit (EffectiveMetaRobots walks
    // up), but an editor opening the page should see "Inherit" selected instead of an empty
    // dropdown.
    //
    // Never overwrites an explicit choice: only a blank is filled, so an editor who picked
    // "noindex, follow" keeps it across every later re-publish.
    private void EnsureMetaRobotsDefault(IContent content)
    {
        // Re-fetch by id - the notification's snapshot can predate the Meta Data tab added earlier
        // in the same boot, so Properties may not know about metaRobots yet (same stale-snapshot
        // trap as SiteStructureBootstrapper's node seeding).
        IContent? fresh = _contentService.GetById(content.Id);
        if (fresh is null || !fresh.Properties.Contains("metaRobots"))
        {
            return;
        }

        if (!string.IsNullOrEmpty(fresh.GetValue<string>("metaRobots")))
        {
            return;
        }

        // DropDown.Flexible deserializes its source as string[], so the value must be seeded as a
        // JSON array - a raw string throws at render time.
        fresh.SetValue("metaRobots", "[\"Inherit\"]");
        _contentService.Save(fresh);
    }

    private void EnsureFolder(IContent content, string folderAlias, string folderName)
    {
        // Classification note: Umbraco's content tree paging API, not IPublishedContent.Children()
        // (removed in v18) - see docs/umbraco-scaffolding.md section 12.
        IEnumerable<IContent> children = _contentService.GetPagedChildren(
            content.Id, 0, 100, out _, Array.Empty<string>(), null, null, true);

        bool alreadyHasFolder = children.Any(c =>
            c.ContentType.Alias.Equals(folderAlias, StringComparison.OrdinalIgnoreCase));

        if (alreadyHasFolder)
        {
            return;
        }

        // The folder is only creatable when its type exists - a hand-built install that deleted
        // pageComponentsFolder leaves nothing to create, and Create would throw on an unknown
        // alias.
        IContentType? folderType = _contentTypeService.Get(folderAlias);
        if (folderType is null)
        {
            return;
        }

        IContent folder = _contentService.Create(folderName, content, folderAlias);
        _contentService.Save(folder);

        // "*" is Constants.System.InvariantCulture: an empty culture list publishes zero cultures
        // (a no-op that still reports success). Guid.Empty is not a real user, so the publish
        // silently fails auth - Constants.Security.SuperUserKey is the correct identity here.
        var cultures = new List<CulturePublishScheduleModel> { new() { Culture = Constants.System.InvariantCulture } };
        _ = _contentPublishingService.PublishAsync(folder.Key, cultures, Constants.Security.SuperUserKey);
    }
}
