using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Core.Notifications;
using Varmelast.Umbraco.Routing;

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

        builder.SetContentLastChanceFinder<NotFoundPageContentFinder>();

        // The language switch (VU-6/VU-7): culture from the varmelast_dk#lang cookie, and "/"
        // resolved to the home page. Inserted at the FRONT of the finder collection rather than
        // registered alongside it - it has to run before Umbraco's own UrlProvider finder, which
        // would otherwise resolve "/" to the siteRoot node and run its redirect view instead.
        builder.ContentFinders().Insert<LanguageContentFinder>(0);
    }
}
