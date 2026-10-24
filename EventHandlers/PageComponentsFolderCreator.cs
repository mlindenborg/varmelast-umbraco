using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.ContentPublishing;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.Services;

namespace Varmelast.Umbraco.EventHandlers;

// Creates the per-page "Components" folder (pageComponentsFolder) under every page-like node the
// first time that node is published - so the local components an editor picks in the page's own
// Components tab always have a home, no matter which path created the page (backoffice Create
// dialog included).
//
// The page-like alias list has to be maintained: every new page document type this project grows
// needs an entry here, or its pages never get a Components folder. See docs/umbraco-scaffolding.md
// section 11.
public class PageComponentsFolderCreator : INotificationHandler<ContentPublishedNotification>
{
    // Content-type aliases, not template aliases - a page rendered through several theme templates
    // (homePage via homePageVarmelast.cshtml today, more themes later) needs exactly one entry,
    // keyed by its own content type alias.
    private static readonly HashSet<string> _pageAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "homePage",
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
            }
        }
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
