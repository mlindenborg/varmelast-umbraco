using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Core.Notifications;

namespace Varmelast.Umbraco.EventHandlers;

// Registers the two structural pieces this project adds to Umbraco's pipeline (discovered by
// Program.cs's .AddComposers()):
//
//   - SiteStructureBootstrapper, which seeds and re-heals the whole content scaffold on every boot
//     (idempotent - see its own header).
//   - PageComponentsFolderCreator, which gives every page its local Components folder the moment it
//     is published, whichever path created it.
public class SiteStructureComposer : IComposer
{
    public void Compose(IUmbracoBuilder builder)
    {
        builder.AddNotificationHandler<ContentPublishedNotification, PageComponentsFolderCreator>();
        builder.AddNotificationAsyncHandler<UmbracoApplicationStartedNotification, SiteStructureBootstrapper>();

        // Custom 404 (VU-3): an unmatched URL lands on the site's own notFoundPage node rather than
        // Umbraco's generic page. Ordered AFTER the bootstrapper - nothing depends on order here,
        // but the finder needs the node to exist to be useful, and this keeps that obvious.
        builder.SetContentLastChanceFinder<NotFoundPageContentFinder>();
    }
}
