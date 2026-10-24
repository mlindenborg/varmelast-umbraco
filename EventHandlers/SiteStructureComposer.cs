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
    }
}
