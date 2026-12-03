using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using Umbraco.Cms.Core;
using Umbraco.Cms.Core.Events;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.ContentPublishing;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Cms.Core.PropertyEditors;
using Umbraco.Cms.Core.Serialization;
using Umbraco.Cms.Core.Services;
using Umbraco.Cms.Core.Services.OperationStatus;
using Umbraco.Cms.Core.Strings;
using Varmelast.Umbraco.Routing;

namespace Varmelast.Umbraco.EventHandlers;

// The one structural bootstrapper for this project. Creates the whole scaffold from scratch on a
// fresh install, and re-heals it on every later boot:
//
//   The content tree, one per site:
//   siteRoot type + node
//   +-- homePage type + node
//   |   +-- pageComponentsFolder type + node  (per page)
//   |   +-- notFoundPage type + node
//   +-- globalComponentsFolder type + node  (per site)
//   +-- every component type, creatable under either folder
//
// Plus, code-side only: the pageComponentsFolder/globalComponentsFolder content types, the
// Page/Global Components Picker data types, the varmelastHeroComponent component type, and the
// homePageVarmelast template wired to Views/Themes/Varmelast/homePageVarmelast.cshtml.
//
// Deliberately smaller than the reference repo's ShopContentTypeBootstrapper: that one owns a
// whole ecommerce module, its own canonical content-type keys and its per-theme template matrix.
// This one only owns the scaffolding standard in docs/umbraco-scaffolding.md sections 2-11.
// Every step is an idempotent Ensure* - a re-run on an already-seeded install is a no-op, never a
// duplicate-alias failure (doc section 7).
public class SiteStructureBootstrapper : INotificationAsyncHandler<UmbracoApplicationStartedNotification>
{
    // The theme this project ships. Theme selection IS folder presence (ThemeFolders.ThemeExists),
    // so exactly one theme means the theme templates can also be stamped unambiguously.
    private const string ThemeFolder = "Varmelast";

    private const string SiteRootAlias = "siteRoot";
    private const string HomePageAlias = "homePage";
    private const string HomeTemplateAlias = "homePageVarmelast";
    private const string SiteRootTemplateAlias = "siteRoot";
    private const string PageComponentsFolderAlias = "pageComponentsFolder";
    private const string GlobalComponentsFolderAlias = "globalComponentsFolder";

    // The article page type (VU-42) and its two region pickers.
    private const string ArticlePageAlias = "varmelastArticlePage";
    private const string ArticleTemplateAlias = "articlePageVarmelast";
    private const string ArticleMainPickerName = "Article Main Components Picker";
    private const string ArticleSidebarPickerName = "Article Sidebar Components Picker";

    // The heat-data component (VU-59): a mount point for the Angular heat-data app, which brings
    // its own bundle and reads everything it displays from an API. It carries no page properties
    // for that reason - it exists to be placeable, not to hold data.
    private const string HeatDataComponentAlias = "varmelastHeatDataComponent";

    // The heat-data settings container (VU-60). It holds no properties of its own in this story:
    // the upstream base URL and context-site key already live on siteRoot's Site Settings tab
    // (VU-59), because the component reads the same two values and a second copy would drift. What
    // this type is for is the container VU-61 and VU-62 hang their map objects and value mappings
    // off, so it has to exist and be allowed under siteRoot before those stories land.
    private const string HeatDataSettingsAlias = "varmelastHeatDataSettings";

    // The heat map's objects (VU-61): one node per plant, heat pump, tank or biogas site drawn on
    // the heat map, as a child of the heat data settings container above.
    private const string HeatDataPlantAlias = "varmelastHeatDataPlant";

    // The heat-data legend's value mappings (VU-62): one node per sensor key, as a child of the heat
    // data settings container above.
    private const string HeatDataValueMappingAlias = "varmelastHeatDataValueMapping";

    // The heat-data dictionary (VU-63): one node holding every string the app displays, as a child
    // of the heat data settings container above.
    private const string HeatDataDictionaryAlias = "varmelastHeatDataDictionary";

    // The element type a single legend.plantTitle entry is - the one field in the dictionary that is
    // a list of objects rather than a flat string.
    private const string HeatDataPlantTitleAlias = "varmelastHeatDataPlantTitle";

    // The site's custom 404 page (VU-3). notFoundPage sits under homePage like any nested page;
    // NotFoundPageContentFinder is what routes an unmatched URL to it at request time. It has no
    // template constant of its own since VU-3: it renders through ArticleTemplateAlias, because the
    // live 404 is an article page.
    private const string NotFoundPageAlias = "notFoundPage";

    // A section page (VU-51): a node that organises a section in the tree and redirects to its first
    // child. It carries no content of its own - /lastfordeling on the live site 301s to
    // /lastfordeling/hvad-er-lastfordeling - so its template is a redirect rather than a layout.
    private const string SectionPageAlias = "sectionPage";
    private const string SectionTemplateAlias = "sectionPageVarmelast";

    // Every component type this bootstrapper knows about. All of them are creatable in both
    // component folders and pickable through both component pickers - the two gates are separate
    // (doc section 9, steps 3-4).
    //
    // varmelastPartnerItem is deliberately absent: it is a CHILD of a varmelastPartnersComponent,
    // not a page-level component, so it must not appear in the "Page Components" picker. It is
    // wired in EnsurePartnersComponentTypeAsync instead. The two day-ahead plan child types are
    // absent for the same reason and wired in EnsureDayaheadPlanComponentTypeAsync.
    private static readonly string[] ComponentAliases =
        { "varmelastHeroComponent", "varmelastPartnersComponent", "varmelastKeyFiguresComponent", "varmelastSplitBoxComponent", "varmelastSplitTextBoxComponent", "varmelastDayaheadPlanComponent" };

    // Every content type whose text is page content, and therefore needs a language version
    // (VU-7). Distinct from ComponentAliases, which is about where a component may be created: this
    // list also carries the page types and the child item types a section is made of, so an editor
    // can translate a section's tiles as well as the page holding them.
    //
    // Deliberately absent: the two folder types, which hold no text, and Umbraco's own built-ins
    // (File, Folder, Image, Member, the media types), which this project does not own.
    private static readonly string[] CultureVariantAliases =
    {
        SiteRootAlias,
        "homePage",
        "notFoundPage",
        "varmelastArticlePage",
        "sectionPage",

        // The components, and the child items a section is built from.
        "varmelastCalloutComponent",
        "varmelastArticleFactBoxComponent",
        "varmelastTextBlockComponent",
        "varmelastHeroComponent",
        "varmelastPartnersComponent",
        "varmelastPartnerItem",
        "varmelastKeyFiguresComponent",
        "varmelastSplitBoxComponent",
        "varmelastSplitMediaBoxComponent",
        "varmelastFactBoxComponent",
        "varmelastSplitTextBoxComponent",

        // Day-ahead plan (VU-46), plus the two child kinds its list and legend are made of.
        "varmelastDayaheadPlanComponent",
        "varmelastDayaheadPlanItem",
        "varmelastDayaheadPlanLegendItem",

        // The heat-data dictionary (VU-63): every string the app displays. Culture-variant because it
        // is text an editor will translate, and the dev install already carries both languages.
        HeatDataDictionaryAlias,
    };

    // Every page-like type that needs meta data. siteRoot is deliberately absent: it only redirects
    // (Views/siteRoot.cshtml) and is never indexed, so a Meta Data tab on it would be dead weight an
    // editor could fill in and never see rendered.
    //
    // notFoundPage is here since VU-3 made it an article-shaped page carrying editor content, which
    // is exactly what a Meta Data tab is for. It stays noindex,follow regardless, through
    // PublishedContentExtensions.NoIndexAliases.
    private static readonly string[] PageLikeAliases = { "homePage", "varmelastArticlePage", "notFoundPage" };

    // The Meta Robots dropdown contents. "Inherit" first because it is the default value a fresh
    // property gets, and PublishedContentExtensions.EffectiveMetaRobots is what resolves it by
    // walking the ancestor chain.
    private static readonly string[] MetaRobotsOptions =
        ["Inherit", "index, follow", "index, nofollow", "noindex, follow", "noindex, nofollow"];

    private readonly IContentTypeService _contentTypeService;
    private readonly IDataTypeService _dataTypeService;
    private readonly IContentService _contentService;
    private readonly IContentPublishingService _contentPublishingService;
    private readonly ITemplateService _templateService;
    private readonly IShortStringHelper _shortStringHelper;
    private readonly PropertyEditorCollection _propertyEditors;
    private readonly IConfigurationEditorJsonSerializer _configurationEditorJsonSerializer;
    private readonly IWebHostEnvironment _environment;
    private readonly ILogger<SiteStructureBootstrapper> _logger;

    public SiteStructureBootstrapper(
        IContentTypeService contentTypeService,
        IDataTypeService dataTypeService,
        IContentService contentService,
        IContentPublishingService contentPublishingService,
        ITemplateService templateService,
        IShortStringHelper shortStringHelper,
        PropertyEditorCollection propertyEditors,
        IConfigurationEditorJsonSerializer configurationEditorJsonSerializer,
        IWebHostEnvironment environment,
        ILogger<SiteStructureBootstrapper> logger)
    {
        _contentTypeService = contentTypeService;
        _dataTypeService = dataTypeService;
        _contentService = contentService;
        _contentPublishingService = contentPublishingService;
        _templateService = templateService;
        _shortStringHelper = shortStringHelper;
        _propertyEditors = propertyEditors;
        _configurationEditorJsonSerializer = configurationEditorJsonSerializer;
        _environment = environment;
        _logger = logger;
    }

    public async Task HandleAsync(UmbracoApplicationStartedNotification notification, CancellationToken cancellationToken)
    {
        Guid userKey = Constants.Security.SuperUserKey;

        // FIRST, before any content type: the two Components pickers must exist, or each page
        // type's creation path finds no picker and silently builds itself without a Components tab
        // (doc section 10).
        await EnsureComponentPickerDataTypesAsync(userKey);

        IContentType? siteRootType = await EnsureSiteRootTypeAsync(userKey);
        await EnsureSiteSettingsTabAsync(userKey);

            // The cookie/GDPR banner's own tab (VU-66). Separate from Site Settings rather than
            // appended to it: it is a different concern with its own on/off switch and its own
            // colour and copy fields, and an editor should be able to find it without scrolling past
            // the nav links and the footer menu.
            await EnsureCookieBannerTabAsync(userKey);

        // The two component folder types, before any component type is allowed into them.
        await EnsureComponentsFolderTypeAsync(
            PageComponentsFolderAlias, "Components", "Components belonging to a single page.", userKey);
        await EnsureComponentsFolderTypeAsync(
            GlobalComponentsFolderAlias, "Global Components", "Components shared across every page of this site.", userKey);

        int? homeTemplateId = await EnsureHomePageTypeAsync(siteRootType, userKey);

        // Article page (VU-42). After homePage, because it needs the parent to allow it as a child
        // and the pickers created by the first line of this method.
        int? articleTemplateId = await EnsureArticlePageTypeAsync(userKey);

        // Callout (VU-47). Registers itself into the sidebar picker, so it must run after
        // EnsureArticlePageTypeAsync has created that picker's data type.
        await EnsureCalloutComponentTypeAsync(userKey);

        // Fact box (VU-48). Registers itself into the main picker, so it runs here for the same
        // reason the callout does: the picker's data type has to exist first.
        await EnsureArticleFactBoxComponentTypeAsync(userKey);

        // Text block (VU-49). Also a main-picker component, so it runs here for the same reason.
        await EnsureTextBlockComponentTypeAsync(userKey);

        IContentType? heroType = await EnsureHeroComponentTypeAsync(userKey);

        await EnsureKeyFiguresComponentTypeAsync(userKey);

        // Split Box (VU-30). The section plus its two child box types.
        await EnsureSplitBoxComponentTypeAsync(userKey);

        // Split Text Box (VU-31).
        await EnsureSplitTextBoxComponentTypeAsync(userKey);

        // Partners (VU-33). After homePage's Components folder types exist above, because the
        // section and its tiles must be allowed into those folders by the ComponentAliases loop
        // further down.
        IContentType? partnersType = await EnsurePartnersComponentTypeAsync(userKey);

          // Day-ahead Plan (VU-46). After the folders exist above, same reason as the section types:
          // the section must be allowed into them by the ComponentAliases loop further down.
          await EnsureDayaheadPlanComponentTypeAsync(userKey);

        // Heat data (VU-59). After the folders exist above, same reason: it must be allowed into
        // them, and the page picker it registers into has to exist first.
        await EnsureHeatDataComponentTypeAsync(userKey);

        // Heat data settings (VU-60). The container VU-61's map objects and VU-62's value mappings
        // will hang off, so it is allowed as a child of siteRoot now rather than in those stories -
        // a type that cannot be placed is a type nothing can hang from.
        await EnsureHeatDataSettingsTypeAsync(userKey);

        // The map object type (VU-61), beside the container it is allowed under: a type that cannot
        // be placed is a type the plants cannot be created as.
        await EnsureHeatDataPlantTypeAsync(userKey);

        // The legend's value-mapping type (VU-62), beside the same container.
        await EnsureHeatDataValueMappingTypeAsync(userKey);

        // The dictionary type (VU-63), and the element type its one list field is made of.
        await EnsureHeatDataDictionaryTypeAsync(userKey);

        // The custom 404 page (VU-3). Runs after homePage exists: it needs the parent type to allow
        // notFoundPage as a child, and homePage is created in this same method.
        int? notFoundTemplateId = await EnsureNotFoundPageTypeAsync(userKey);

        // A section page redirects to its first child, so it needs no template content beyond that.
        int? sectionTemplateId = await EnsureSectionPageTypeAsync(userKey);

        // After the type is whole, heal the nodes made while it was not.
        await EnsureSectionPageNodeTemplatesAsync(userKey);

        // The Navigation tab on the two page types that appear in a navigation, then the values on the
        // nodes that predate it. Both halves are needed: the tab is what an editor fills in, and the
        // value pass is what keeps the existing pages in the navs.
        await EnsureNavigationTabsAsync(userKey);
        await EnsureNavigationValuesAsync(userKey);

        // Meta data on every page-like type (VU-2). Runs after the page types above exist, because
        // homePage is created in this same method - a pass before it would find nothing to heal -
        // and it re-resolves each alias rather than reusing the caller's object, since the in-memory
        // copies held onto by the Ensure* steps above predate every property this pass adds.
        await EnsureMetaDataTabsAsync(userKey);

        // Only after every component type exists: make each one creatable in both folders and
        // pickable in both pickers.
        foreach (string componentAlias in ComponentAliases)
        {
            IContentType? componentType = _contentTypeService.Get(componentAlias);
            if (componentType is null)
            {
                continue;
            }

            await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, componentAlias, PageComponentsFolderAlias, userKey);
            await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, componentAlias, GlobalComponentsFolderAlias, userKey);
            await EnsureComponentPickableAsync(componentType, userKey);
        }

        // Culture variants (VU-7) before any content exists, so the seeded nodes carry their values
        // in the default language from the start rather than being invariant and then reparented.
        await EnsureCultureVariantsAsync(userKey);

        // Property-level variants (VU-7). The type pass above is only half the mechanism - see the
        // method for why both are needed.
        await EnsureCultureVariantPropertiesAsync(userKey);

        // Content nodes last - they reference the types/templates created above.
        await EnsureSiteContentNodesAsync(homeTemplateId, notFoundTemplateId, userKey);

        // Last of the 404's four parts (VU-3), and after the nodes for one reason: the seed above
        // must be able to read a value an editor wrote into the 404's old plain-text field on the
        // one boot where the type and the node are healed together, and a field already removed from
        // its type is unreadable on its node.
        await RemoveLegacyNotFoundBodyTextAsync(userKey);

        // The heat map's 31 objects (VU-61), under the heat data settings container. Same reason as
        // the nodes above, plus one of its own: the container sits under siteRoot, so a call before
        // EnsureSiteContentNodesAsync would find no parent to hang the plants from.
        await EnsureHeatDataPlantsAsync(userKey);

        // The legend's 16 value mappings (VU-62), under the same container, and after the plants
        // that create it: the container node is created by the call above, so this one can simply
        // find it.
        await EnsureHeatDataValueMappingsAsync(userKey);

        // The dictionary itself (VU-63), and last of the three: it needs the container, and its own
        // type to exist first.
        await EnsureHeatDataDictionaryNodeAsync(userKey);

        _logger.LogInformation(
            "SiteStructure: homePage, {HomeTemplate} template, both component folders, 4 component pickers and {Components} component type(s) ensured.",
            HomeTemplateAlias,
            ComponentAliases.Length);
    }

    // ---------------------------------------------------------------------------------------------
    // Content types
    // ---------------------------------------------------------------------------------------------

    // The physical content root. AllowedAsRoot is healed, not only set-on-create: a root type that
    // cannot be placed at the root of the tree is useless.
    private async Task<IContentType?> EnsureSiteRootTypeAsync(Guid userKey)
    {
        IContentType? siteRootType = _contentTypeService.Get(SiteRootAlias);
        if (siteRootType is null)
        {
            siteRootType = new ContentType(_shortStringHelper, Constants.System.Root)
            {
                Alias = SiteRootAlias,
                Name = "Site Root",
                Icon = "icon-home",
                Description = "Top-level node for a single site.",
                AllowedAsRoot = true,
            };

            Attempt<ContentTypeOperationStatus> createAttempt = await _contentTypeService.CreateAsync(siteRootType, userKey);
            if (!createAttempt.Success)
            {
                _logger.LogWarning("Failed to create the siteRoot content type: {Status}", createAttempt.Result);
                return null;
            }

            _logger.LogInformation("Created the siteRoot content type.");
            siteRootType = _contentTypeService.Get(SiteRootAlias) ?? siteRootType;
        }

        if (!siteRootType.AllowedAsRoot)
        {
            siteRootType.AllowedAsRoot = true;
            Attempt<ContentTypeOperationStatus> rootAttempt = await _contentTypeService.UpdateAsync(siteRootType, userKey);
            if (!rootAttempt.Success)
            {
                _logger.LogWarning("Failed to mark siteRoot as allowed at root: {Status}", rootAttempt.Result);
            }
        }

        // Views/siteRoot.cshtml is theme-agnostic (the 302 to the real home page), so this template
        // is registered unconditionally - unlike the per-theme ones, there is no ThemeExists to
        // gate on.
        await ContentTypeEnsure.EnsureTemplateAsync(
            _contentTypeService, _templateService, _logger, siteRootType,
            "Site Root", SiteRootTemplateAlias, userKey);

        return siteRootType;
    }

    // The "Site Settings" tab on siteRoot (VU-35): everything the shared chrome renders from one place.
    // Header and footer both read the contact block, so it is entered once here (VU-36 reuses it).
    // Nothing is seeded: the navigation links point at pages that do not exist yet, and an empty
    // language switch URL keeps the EN link hidden until the translation stories land (VU-6, VU-7).
    private async Task EnsureSiteSettingsTabAsync(Guid userKey)
    {
        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");
        IDataType? urlPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Multi URL Picker", "Umbraco.MultiUrlPicker");

        (string Alias, string Name, IDataType? Type)[] properties =
        {
            ("logo", "Logo", mediaPicker),
            ("navigationLinks", "Navigation Links", urlPicker),
            ("contactName", "Contact Name", textstring),
            ("contactAddress", "Contact Address", textarea),
            ("contactPhone", "Contact Phone", textstring),
            ("contactEmail", "Contact Email", textstring),
            // The footer's menu (VU-36). Its own list rather than a reuse of navigationLinks: the
            // footer's links (Cookies, Kontakt on the live site) are not the site navigation, and
            // an editor should be able to change one without changing the other.
            ("footerMenu", "Footer Menu", urlPicker),
            // The heat-data app's mount point (VU-59). Where the app calls for its data, which site's
            // data it asks for, and where the app itself is served from.
            //
            // heatDataApiHost is the UPSTREAM: the third-party API the server fetches live sensor
            // readings from. It is not the app's apiHost, and the two must diverge from VU-64 on -
            // the app's apiHost points at this site once the app's editor-owned data is served from
            // here, while the upstream stays wherever the live data lives.
            //
            // heatDataAppHost is the app's apiHost (VU-64's flip). Empty means "the origin serving
            // this page", which is what makes the app work on any host without a seeded value; the
            // setting exists so the flip and its rollback are one field an editor can change.
            ("heatDataApiHost", "Heat Data API Host", textstring),
            ("heatDataApiContextSite", "Heat Data API Context Site", textstring),
            ("heatDataAppHost", "Heat Data App Host", textstring),
        };

        foreach ((string alias, string name, IDataType? type) in properties)
        {
            // Re-resolved for every property: the helper saves the type each time, so a copy held from
            // the previous iteration predates that save.
            IContentType? siteRootType = _contentTypeService.Get(SiteRootAlias);
            if (siteRootType is null)
            {
                return;
            }

            await ContentTypeEnsure.EnsureContentTypePropertyAsync(
                _contentTypeService, _shortStringHelper, _logger, siteRootType,
                "siteSettings", alias, name, type, userKey,
                groupName: "Site Settings", createGroupIfMissing: true);
        }
    }

    // The cookie/GDPR banner (VU-66). Vendors Silktide Consent Manager (MIT) rather than
    // hand-rolling an accept/reject state machine - see Views/Components/_ConsentBanner.cshtml, which
    // is a straight port of umbraco-template's partial with the dictionary lookups replaced by the
    // same defaults written as literals, because this project seeds no dictionary.
    //
    // A TAB, not another field group on the Site Settings tab: this is a different concern with its
    // own on/off switch and its own colours and copy, and an editor should find it without scrolling
    // past the nav links and the footer menu. Same two-part shape as the Meta Data tab - a
    // PropertyGroupType.Tab plus one Group nested inside it, because Umbraco encodes that nesting as
    // the compound alias "{tabAlias}/{groupAlias}" rather than a parent field on the model.
    //
    // Every field falls back to a known-good default in the view, so a fresh install with an
    // untouched tab still renders a working banner. That is why cookieBannerDisabled is inverted: an
    // unset Yes/No reads back false, so naming it "cookieBannerEnabled" would ship the banner OFF on
    // every fresh install.
    private async Task EnsureCookieBannerTabAsync(Guid userKey)
    {
        IContentType? siteRootType = _contentTypeService.Get(SiteRootAlias);
        if (siteRootType is null)
        {
            return;
        }

        const string tabAlias = "cookieBanner";
        const string groupAlias = "cookieBanner/cookieBanner";

        List<PropertyGroup> groups = siteRootType.PropertyGroups.ToList();
        bool changed = false;

        // An earlier pass put the fields in a bare Group carrying the tab's alias. Renaming it into
        // the tab keeps every field: Umbraco stores property VALUES against the property type's own id
        // rather than its alias, so a rename carries them across. Done before the tab is added, so
        // the two never share an alias.
        PropertyGroup? flatGroup = groups.FirstOrDefault(g => g.Alias == tabAlias && g.Type == PropertyGroupType.Group);
        if (flatGroup is not null)
        {
            flatGroup.Alias = groupAlias;
            changed = true;
        }

        if (!groups.Any(g => g.Alias == tabAlias && g.Type == PropertyGroupType.Tab))
        {
            groups.Add(new PropertyGroup(isPublishing: false)
            {
                Name = "Cookie Banner",
                Alias = tabAlias,
                Type = PropertyGroupType.Tab,
            });
            changed = true;
        }

        if (!groups.Any(g => g.Alias == groupAlias))
        {
            groups.Add(new PropertyGroup(isPublishing: false)
            {
                Name = "Cookie Banner",
                Alias = groupAlias,
                Type = PropertyGroupType.Group,
            });
            changed = true;
        }

        if (changed)
        {
            // Assigned back through the setter, not mutated in place - an in-place Add silently fails
            // to persist when the type started with no groups, and surfaces later as "No PropertyType
            // exists with the supplied alias" at runtime.
            siteRootType.PropertyGroups = new PropertyGroupCollection(groups);

            Attempt<ContentTypeOperationStatus> tabAttempt = await _contentTypeService.UpdateAsync(siteRootType, userKey);
            if (!tabAttempt.Success)
            {
                _logger.LogWarning("Failed to add the Cookie Banner tab to {Alias}: {Status}", SiteRootAlias, tabAttempt.Result);
                return;
            }
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? trueFalse = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Truefalse", "Umbraco.TrueFalse");

        (string Alias, string Name, IDataType? Type)[] properties =
        {
            // Deliberately inverted - see above.
            ("cookieBannerDisabled", "Disable the cookie banner", trueFalse),

            // Textstring, not a dropdown: Umbraco's flexible dropdown stores a JSON array string and
            // reading it back needs value-list parsing for no benefit here - four fixed values an
            // editor types verbatim, validated against an allowlist in the view.
            ("cookieBannerPosition", "Banner position", textstring),
            ("cookieBannerIconPosition", "Reopen icon position", textstring),

            // Hex colours written straight into an inline style block; validated in the view.
            ("cookieBannerPrimaryColor", "Primary colour (hex)", textstring),
            ("cookieBannerBackgroundColor", "Background colour (hex)", textstring),
            ("cookieBannerTextColor", "Text colour (hex)", textstring),
            ("cookieBannerIconColor", "Icon colour (hex)", textstring),
            ("cookieBannerIconBackgroundColor", "Icon background colour (hex)", textstring),

            // Banner body copy.
            ("cookieBannerDescription", "Banner text", textarea),

            // The two fixed categories' labels and descriptions.
            ("cookieBannerNecessaryLabel", "Necessary label", textstring),
            ("cookieBannerNecessaryDescription", "Necessary description", textarea),
            ("cookieBannerAnalyticsLabel", "Analytics label", textstring),
            ("cookieBannerAnalyticsDescription", "Analytics description", textarea),

            // The prompt's buttons, each with an optional aria-label override.
            ("cookieBannerAcceptAllButtonText", "Accept all button", textstring),
            ("cookieBannerAcceptAllButtonAccessibleLabel", "Accept all aria-label", textstring),
            ("cookieBannerRejectButtonText", "Reject button", textstring),
            ("cookieBannerRejectButtonAccessibleLabel", "Reject aria-label", textstring),
            ("cookieBannerPreferencesButtonText", "Preferences button", textstring),
            ("cookieBannerPreferencesButtonAccessibleLabel", "Preferences aria-label", textstring),

            // The preferences modal.
            ("cookieBannerPreferencesTitle", "Preferences title", textstring),
            ("cookieBannerPreferencesDescription", "Preferences text", textarea),
            ("cookieBannerSaveButtonText", "Save button", textstring),
            ("cookieBannerSaveButtonAccessibleLabel", "Save aria-label", textstring),
        };

        foreach ((string alias, string name, IDataType? type) in properties)
        {
            // Re-resolved for every property: the helper saves the type each time, so a copy held from
            // the previous iteration predates that save.
            IContentType? typeToHeal = _contentTypeService.Get(SiteRootAlias);
            if (typeToHeal is null)
            {
                return;
            }

            await ContentTypeEnsure.EnsureContentTypePropertyAsync(
                _contentTypeService, _shortStringHelper, _logger, typeToHeal,
                groupAlias, alias, name, type, userKey,
                groupName: "Cookie Banner", createGroupIfMissing: true);
        }
    }

    // The two container types components live in. Distinct from a component being pickable - this
    // gate is only about where a component node may be created (doc section 9, step 3).
    private async Task EnsureComponentsFolderTypeAsync(string alias, string name, string description, Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get(alias);
        if (existing is not null)
        {
            return;
        }

        var folderType = new ContentType(_shortStringHelper, Constants.System.Root)
        {
            Alias = alias,
            Name = name,
            Icon = "icon-folder",
            Description = description,
        };

        Attempt<ContentTypeOperationStatus> createAttempt = await _contentTypeService.CreateAsync(folderType, userKey);
        if (!createAttempt.Success)
        {
            _logger.LogWarning("Failed to create the {Alias} content type: {Status}", alias, createAttempt.Result);
        }
    }

    // The single generic page type: the site's home page, and any page nested under it (allowed as
    // a child of itself, which is what makes nested pages work without a second page type).
    private async Task<int?> EnsureHomePageTypeAsync(IContentType? siteRootType, Guid userKey)
    {
        IContentType? homePageType = _contentTypeService.Get(HomePageAlias);
        bool created = false;
        if (homePageType is null)
        {
            var contentType = new ContentType(_shortStringHelper, Constants.System.Root)
            {
                Alias = HomePageAlias,
                Name = "Page",
                Icon = "icon-home",
                Description = "A page in this site - the site's own home page, or any page nested under it.",
            };

            Attempt<ContentTypeOperationStatus> createAttempt = await _contentTypeService.CreateAsync(contentType, userKey);
            if (!createAttempt.Success)
            {
                _logger.LogWarning("Failed to create the homePage content type: {Status}", createAttempt.Result);
                return null;
            }

            created = true;
            homePageType = _contentTypeService.Get(HomePageAlias);
            if (homePageType is null)
            {
                return null;
            }
        }

        // The theme's page template - only registered when the theme's folder actually ships, so a
        // deployment that does not carry Views/Themes/Varmelast/ does not advertise a template with
        // no view behind it.
        int? homeTemplateId = _environment.ThemeExists(ThemeFolder)
            ? await ContentTypeEnsure.EnsureTemplateAsync(
                _contentTypeService, _templateService, _logger, homePageType,
                $"Content Page ({ThemeFolder})", HomeTemplateAlias, userKey, healTemplateName: true)
            : null;

        // Components tab on the generic page type: page-local picks + site-wide picks. Self-healing
        // - a hand-made tab holding only half of these two properties is completed, not replaced.
        await EnsureComponentsTabAsync(homePageType, userKey);

        // siteRoot -> homePage. Done here rather than in EnsureSiteRootTypeAsync so the ordering
        // never depends on which handler happens to run first.
        if (siteRootType is not null)
        {
            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(_contentTypeService, _logger, siteRootType, HomePageAlias, userKey);
        }

        // homePage -> homePage: nested pages.
        await ContentTypeEnsure.EnsureChildTypeAllowedAsync(_contentTypeService, _logger, homePageType, HomePageAlias, userKey);

        // homePage -> Components (the page-local folder PageComponentsFolderCreator makes).
        await ContentTypeEnsure.EnsureChildTypeAllowedAsync(_contentTypeService, _logger, homePageType, PageComponentsFolderAlias, userKey);

        // siteRoot -> Global Components: site-wide components sit as a sibling of homePage, not
        // inside it (doc section 2).
        if (siteRootType is not null)
        {
            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(_contentTypeService, _logger, siteRootType, GlobalComponentsFolderAlias, userKey);
        }

        // With exactly one theme shipped, its template is also what a new Page should default to -
        // otherwise the default stays the bare "Page" stub Umbraco auto-creates (no view, blank
        // output). Only ever replaces that stub (or nothing): an editor's own default is kept.
        if (homeTemplateId.HasValue && ThemeExists(ThemeFolder))
        {
            IContentType freshHome = _contentTypeService.Get(HomePageAlias) ?? homePageType;
            bool defaultIsStub = freshHome.DefaultTemplate is null
                || freshHome.DefaultTemplate.Alias.Equals(HomePageAlias, StringComparison.OrdinalIgnoreCase);

            if (defaultIsStub)
            {
                ITemplate? homeTemplate = freshHome.AllowedTemplates?.FirstOrDefault(t => t.Id == homeTemplateId.Value);
                if (homeTemplate is not null)
                {
                    freshHome.SetDefaultTemplate(homeTemplate);
                    Attempt<ContentTypeOperationStatus> defaultAttempt = await _contentTypeService.UpdateAsync(freshHome, userKey);
                    if (!defaultAttempt.Success)
                    {
                        _logger.LogWarning("Failed to set {Template} as homePage's default template: {Status}", HomeTemplateAlias, defaultAttempt.Result);
                    }
                    else
                    {
                        homePageType.SetDefaultTemplate(homeTemplate);
                    }
                }
            }
        }

        if (created)
        {
            _logger.LogInformation("Created the homePage content type.");
        }

        return homeTemplateId;
    }

    // The Components tab (Page Components + Global Components). Keyed off the two property aliases
    // rather than "is there a group called components": a tab made by hand holding only one of them
    // is completed, while a group-alias check would return early and leave the other property
    // permanently unrenderable (doc section 10).
    private async Task EnsureComponentsTabAsync(IContentType contentType, Guid userKey)
    {
        bool hasPageComponents = contentType.PropertyTypes.Any(p => p.Alias == "components");
        bool hasGlobalComponents = contentType.PropertyTypes.Any(p => p.Alias == "globalComponents");
        if (hasPageComponents && hasGlobalComponents)
        {
            return;
        }

        IDataType? pageComponentsPicker = await _dataTypeService.GetAsync("Page Components Picker");
        IDataType? globalComponentsPicker = await _dataTypeService.GetAsync("Global Components Picker");
        if (pageComponentsPicker is null && globalComponentsPicker is null)
        {
            _logger.LogWarning(
                "Could not resolve the Page/Global Components Picker data types - skipping the Components tab on {ContentTypeAlias}.",
                contentType.Alias);
            return;
        }

        PropertyGroup? componentsGroup =
            contentType.PropertyGroups.FirstOrDefault(g => g.PropertyTypes!.Any(p => p.Alias is "components" or "globalComponents"))
            ?? contentType.PropertyGroups.FirstOrDefault(g => g.Alias == "components");

        // Assigning a whole new collection through the setter, rather than adding to the existing
        // one in place - the in-place Add silently fails to persist on a type that started with no
        // groups at all.
        List<PropertyGroup> groups = contentType.PropertyGroups.ToList();
        if (componentsGroup is null)
        {
            componentsGroup = new PropertyGroup(isPublishing: false)
            {
                Name = "Components",
                Alias = "components",
                Type = PropertyGroupType.Tab,
            };
            groups.Add(componentsGroup);
            contentType.PropertyGroups = new PropertyGroupCollection(groups);
        }

        if (!hasPageComponents && pageComponentsPicker is not null)
        {
            componentsGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, pageComponentsPicker, "components") { Name = "Page Components" });
        }

        if (!hasGlobalComponents && globalComponentsPicker is not null)
        {
            componentsGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, globalComponentsPicker, "globalComponents") { Name = "Global Components" });
        }

        Attempt<ContentTypeOperationStatus> updateAttempt = await _contentTypeService.UpdateAsync(contentType, userKey);
        if (!updateAttempt.Success)
        {
            _logger.LogWarning("Failed to add the Components tab to {ContentTypeAlias}: {Status}", contentType.Alias, updateAttempt.Result);
        }
    }

    // The reference component: a hero section with a heading, a body text and an optional
    // background image. Deliberately small - doc section 9's own rule is "only create properties
    // an editor actually needs". Add the alias to ComponentAliases when a second one arrives.
    private async Task<IContentType?> EnsureHeroComponentTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastHeroComponent");
        if (existing is not null)
        {
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");

        if (textstring is null || textarea is null)
        {
            _logger.LogWarning("Could not resolve the Textstring/Textarea data types - skipping varmelastHeroComponent.");
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Hero", Alias = "hero" };
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading", Mandatory = true });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textarea, "bodyText") { Name = "Body Text" });
        if (mediaPicker is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, mediaPicker, "backgroundImage") { Name = "Background Image" });
        }

        var componentType = new ContentType(_shortStringHelper, -1)
        {
            Alias = "varmelastHeroComponent",
            Name = "Hero (Varmelast)",
            Icon = "icon-picture",
            AllowedAsRoot = false,
            PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
        };

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService, _logger, componentType, userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the varmelastHeroComponent content type.");
        }

        return created;
    }

    // The partner-tile type. A CHILD of varmelastPartnersComponent, deliberately not page-pickable:
    // a lone tile on a page means nothing without the section heading it belongs under.
    private async Task<IContentType?> EnsurePartnerItemTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastPartnerItem");
        if (existing is not null)
        {
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");
        // "Link" rather than "Textstring" for the URL: the design links each tile to the partner's
        // own site, so an editor should pick/anchor rather than free-type a URL. Umbraco ships a
        // "Link" data type; if it is missing the property is skipped rather than invented.
        IDataType? link = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Link", "Umbraco.MultiUrlPicker");

        if (textstring is null)
        {
            _logger.LogWarning("Could not resolve the Textstring data type - skipping varmelastPartnerItem.");
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Partner", Alias = "partner" };
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "partnerName") { Name = "Partner Name", Mandatory = true });
        if (mediaPicker is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, mediaPicker, "logo") { Name = "Logo", Mandatory = true });
        }
        if (link is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, link, "link") { Name = "Link (optional)" });
        }

        var itemType = new ContentType(_shortStringHelper, -1)
        {
            Alias = "varmelastPartnerItem",
            Name = "Partner (Varmelast)",
            Icon = "icon-flag",
            AllowedAsRoot = false,
            PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
        };

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService, _logger, itemType, userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the varmelastPartnerItem content type.");
        }

        return created;
    }

    // The Partners section: a heading plus a repeatable set of partner tiles.
    //
    // The tiles are child content nodes rather than a Block List or a repeated property - Umbraco
    // has no "repeatable field" without one of those, and the child-node approach keeps the editing
    // model identical to the rest of this project (an editor creates nodes under the section).
    private async Task<IContentType?> EnsurePartnersComponentTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastPartnersComponent");
        if (existing is not null)
        {
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");

        if (textstring is null)
        {
            _logger.LogWarning("Could not resolve the Textstring data type - skipping varmelastPartnersComponent.");
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Partners", Alias = "partners" };
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading", Mandatory = true });

        IContentType? partnersType = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService,
            _logger,
            new ContentType(_shortStringHelper, -1)
            {
                Alias = "varmelastPartnersComponent",
                Name = "Partners (Varmelast)",
                Icon = "icon-organization",
                AllowedAsRoot = false,
                PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
            },
            userKey);

        if (partnersType is null)
        {
            return null;
        }

        // The item type must exist before it can be allowed under the section.
        IContentType? itemType = await EnsurePartnerItemTypeAsync(userKey);
        if (itemType is not null)
        {
            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
                _contentTypeService, _logger, partnersType, itemType.Alias, userKey);
        }

        _logger.LogInformation("Created the varmelastPartnersComponent content type.");
        return partnersType;
    }

    // ---------------------------------------------------------------------------------------------
    // Day-ahead Plan (VU-46)
    // ---------------------------------------------------------------------------------------------

    // The section: a title, a subtitle, a legend and a timeline.
    //
    // The legend and the timeline are two child TYPES rather than one repeatable field, because
    // Umbraco has no repeatable field without a Block List and every other section in this project
    // is built from child nodes (the partner tiles, the split box's two box types). An editor creates
    // the legend entries and the plan entries under the section, in one tree, and each kind only
    // offers the fields it has.
    private async Task<IContentType?> EnsureDayaheadPlanComponentTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastDayaheadPlanComponent");

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");

        if (existing is null)
        {
            if (textstring is null)
            {
                _logger.LogWarning("Could not resolve the Textstring data type - skipping varmelastDayaheadPlanComponent.");
                return null;
            }

            var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textstring, "title") { Name = "Title", Mandatory = true });
            if (textarea is not null)
            {
                // The subtitle is a sentence, not a label, so it gets the textarea the rest of this
                // project gives body text. Not mandatory: an empty one simply renders no <p>.
                propertyGroup.PropertyTypes!.Add(
                    new PropertyType(_shortStringHelper, textarea, "subtitle") { Name = "Subtitle" });
            }

            existing = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = "varmelastDayaheadPlanComponent",
                    Name = "Day-ahead Plan (Varmelast)",
                    Icon = "icon-time",
                    AllowedAsRoot = false,
                    PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
                },
                userKey);

            if (existing is null)
            {
                return null;
            }

            _logger.LogInformation("Created the varmelastDayaheadPlanComponent content type.");
        }
        else
        {
            // Heal path, for an install whose section predates these properties. Exactly the split
            // box's bug in reverse: there the section existed, so the property heal never ran.
            await ContentTypeEnsure.EnsureContentTypePropertyAsync(
                _contentTypeService, _shortStringHelper, _logger, existing,
                "content", "title", "Title", textstring, userKey,
                groupName: "Content", createGroupIfMissing: true);
            await ContentTypeEnsure.EnsureContentTypePropertyAsync(
                _contentTypeService, _shortStringHelper, _logger, existing,
                "content", "subtitle", "Subtitle", textarea, userKey,
                groupName: "Content", createGroupIfMissing: true);
        }

        // Both child kinds, allowed under the section. Ensured OUTSIDE the create-only block above,
        // so a section that already exists still gets them - the split box's children are ensured the
        // same way, for the same reason.
        IContentType? itemType = await EnsureDayaheadPlanItemTypeAsync(userKey);
        if (itemType is not null)
        {
            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
                _contentTypeService, _logger, existing, itemType.Alias, userKey);
        }

        IContentType? legendType = await EnsureDayaheadPlanLegendItemTypeAsync(userKey);
        if (legendType is not null)
        {
            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
                _contentTypeService, _logger, existing, legendType.Alias, userKey);
        }

        // Also pickable in the article page's own main region. The ComponentAliases loop reaches
        // only the two GENERIC pickers - "Page Components Picker" and "Global Components Picker" -
        // and the article's main column has its own separate allow-list, which is why this call is
        // needed at all. Without it the Day-ahead Plan is creatable in a Components folder and
        // listed in the generic pickers, but greyed out on the article page: creatable-but-never-
        // selectable, the same failure mode the callout's registration comment describes.
        //
        // Runs on every boot and is idempotent (the callee returns early once the key is in the
        // filter), so an install that already has the type gets healed on its next start.
        await EnsureComponentPickableInAsync(existing, ArticleMainPickerName, userKey);

        return existing;
    }

    // One row of the timeline: a time, a title, and the circle that carries the tooltip. A CHILD of
    // the section, deliberately not page-pickable: a single row means nothing without the section's
    // title and legend around it.
    private async Task<IContentType?> EnsureDayaheadPlanItemTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastDayaheadPlanItem");
        if (existing is not null)
        {
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? trueFalse = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Truefalse", "Umbraco.TrueFalse");

        if (textstring is null || trueFalse is null)
        {
            _logger.LogWarning("Could not resolve the Textstring or Truefalse data type - skipping varmelastDayaheadPlanItem.");
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };

        // "7.45" is a text label, not a time property: the source prints it verbatim into a 40px
        // box, and an Umbraco time property would re-format it. Textstring keeps the editor's string.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "time") { Name = "Time", Mandatory = true });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "title") { Name = "Title", Mandatory = true });
        if (textarea is not null)
        {
            // The tooltip text. A textarea because it can run to a sentence or two.
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textarea, "tooltip") { Name = "Tooltip" });
        }

        // Checked means grey, unchecked green - the source's --secondary modifier on the circle.
        // Not mandatory, and its label says so, so an editor never has to guess.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, trueFalse, "secondary") { Name = "Secondary (grey)" });

        // The source's --offset modifier, which shifts the row right and turns its arrow. A checkbox
        // rather than an alternating rule because the two live plans stagger differently: the
        // day-ahead plan starts flat and offsets every second row, the intraday plan starts offset
        // and offsets every second row from there. Index parity cannot produce both.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, trueFalse, "offset") { Name = "Offset the row" });

        var itemType = new ContentType(_shortStringHelper, -1)
        {
            Alias = "varmelastDayaheadPlanItem",
            Name = "Day-ahead Plan Item (Varmelast)",
            Icon = "icon-flag",
            AllowedAsRoot = false,
            PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
        };

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService, _logger, itemType, userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the varmelastDayaheadPlanItem content type.");
        }

        return created;
    }

    // One row of the legend: a label plus the same green/grey choice as a plan row's circle.
    private async Task<IContentType?> EnsureDayaheadPlanLegendItemTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastDayaheadPlanLegendItem");
        if (existing is not null)
        {
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? trueFalse = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Truefalse", "Umbraco.TrueFalse");

        if (textstring is null || trueFalse is null)
        {
            _logger.LogWarning("Could not resolve the Textstring or Truefalse data type - skipping varmelastDayaheadPlanLegendItem.");
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "title") { Name = "Title", Mandatory = true });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, trueFalse, "secondary") { Name = "Secondary (grey)" });

        var legendType = new ContentType(_shortStringHelper, -1)
        {
            Alias = "varmelastDayaheadPlanLegendItem",
            Name = "Day-ahead Plan Legend Item (Varmelast)",
            Icon = "icon-flag",
            AllowedAsRoot = false,
            PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
        };

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService, _logger, legendType, userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the varmelastDayaheadPlanLegendItem content type.");
        }

        return created;
    }

    // ---------------------------------------------------------------------------------------------
    // Heat Data (VU-59)
    // ---------------------------------------------------------------------------------------------

    // The heat-data app's mount point. It carries NO properties, and that is deliberate rather than
    // unfinished: everything the app displays comes from an API, so the component type exists to be
    // placeable, not to hold data. A property here would be a second place to look for a setting the
    // app never reads.
    //
    // Registered into the Page Components Picker only - the heat map belongs on a general page
    // (the home page on the live site), not in an article's two regions, so it gets neither of
    // those.
    private async Task EnsureHeatDataComponentTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get(HeatDataComponentAlias);
        if (existing is null)
        {
            existing = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = HeatDataComponentAlias,
                    Name = "Heat Data (Varmelast)",
                    Icon = "icon-thermometer",
                    AllowedAsRoot = false,
                },
                userKey);

            if (existing is null)
            {
                return;
            }

            _logger.LogInformation("Created the {Alias} content type.", HeatDataComponentAlias);
        }

        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, HeatDataComponentAlias, PageComponentsFolderAlias, userKey);
        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, HeatDataComponentAlias, GlobalComponentsFolderAlias, userKey);
        await EnsureComponentPickableInAsync(existing, "Page Components Picker", userKey);
    }

    // ---------------------------------------------------------------------------------------------
    // Heat Data settings (VU-60)
    // ---------------------------------------------------------------------------------------------

    // The container under siteRoot that will hold the heat-data settings. Property-free in this
    // story on purpose: the two values the app needs are already on siteRoot's Site Settings tab
    // (VU-59), so adding them here too would be a second place to look for the same setting. The
    // point of the type right now is that it exists and can be placed - VU-61's map objects and
    // VU-62's value mappings are children of it, and a container that cannot be created is a
    // container those stories cannot build on.
    private async Task EnsureHeatDataSettingsTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get(HeatDataSettingsAlias);
        if (existing is null)
        {
            existing = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = HeatDataSettingsAlias,
                    Name = "Heat Data Settings (Varmelast)",
                    Icon = "icon-settings",
                    AllowedAsRoot = false,
                },
                userKey);

            if (existing is null)
            {
                return;
            }

            _logger.LogInformation("Created the {Alias} content type.", HeatDataSettingsAlias);
        }

        // Allowed under siteRoot only - this is a site-wide settings container, not something that
        // belongs on an arbitrary page.
        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, HeatDataSettingsAlias, SiteRootAlias, userKey);
    }

    // ---------------------------------------------------------------------------------------------
    // Heat data map objects (VU-61)
    // ---------------------------------------------------------------------------------------------

    // The type a single map object is: a plant, heat pump, tank or biogas site drawn on the heat
    // map, as a child of the heat data settings container. Every field the app reads is a property
    // of it, so an editor can move a pin, rewrite its info panel or change its link without a
    // redeploy - which is the whole point of moving these off the upstream API.
    //
    // Deliberately NOT culture-variant. A plant's key, position, colour and link are the same in
    // Danish and English on the live site: they are map geometry, not content. An invariant node
    // also means SetValue without a culture argument is correct, which is the one way to write a
    // property here that cannot take the whole application start down (see EnsureNavigationValues).
    private async Task EnsureHeatDataPlantTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get(HeatDataPlantAlias);
        if (existing is not null)
        {
            return;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? richText = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Rich Text Editor", "Umbraco.RichText");
        IDataType? link = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Multi URL Picker", "Umbraco.MultiUrlPicker");
        IDataType? trueFalse = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Truefalse", "Umbraco.TrueFalse");

        if (textstring is null || richText is null || link is null || trueFalse is null)
        {
            _logger.LogWarning("Could not resolve every data type the heat map's objects need - skipping {Alias}.", HeatDataPlantAlias);
            return;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };

        // key is what the app matches a pin on, so it is mandatory: the seeded nodes and the
        // endpoint both emit it verbatim, and a re-typed one is a pin the app cannot find.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "key") { Name = "Key", Mandatory = true });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "title") { Name = "Title" });

        // The info panel's text. Rich text because the source is rich HTML and the endpoint emits it
        // unchanged - the app hands it straight to innerHTML.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, richText, "text") { Name = "Text" });

        // The panel's link, all three members of it: href, label and target. A Multi URL Picker
        // rather than a URL box because the app reads the label and the target as well as the href.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, link, "link") { Name = "Link" });

        // Strings, not numbers: the live API emits "1070" and the app coerces with +, so a number
        // property would re-format an editor's value and buy nothing.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "posX") { Name = "Position X" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "posY") { Name = "Position Y" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "backgroundColor") { Name = "Background colour" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "borderColor") { Name = "Border colour" });

        // "small" for the 21 markers that render as pins instead of circles, empty for the other 10.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "type") { Name = "Type" });

        // False on every map object, but the endpoint has to emit the fields, so they exist for an
        // editor to turn one on later.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, trueFalse, "showOnGraph") { Name = "Show on graph" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, trueFalse, "showOnGraphLegend") { Name = "Show on graph legend" });

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService,
            _logger,
            new ContentType(_shortStringHelper, -1)
            {
                Alias = HeatDataPlantAlias,
                Name = "Heat Data Plant (Varmelast)",
                Icon = "icon-flag",
                AllowedAsRoot = false,
                PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
            },
            userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the {Alias} content type.", HeatDataPlantAlias);
        }

        // Allowed under the settings container only, exactly as the container is allowed under
        // siteRoot: this is settings data, not something that belongs on an arbitrary page.
        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, HeatDataPlantAlias, HeatDataSettingsAlias, userKey);
    }

    // The container node the plants hang from, then the 31 plants themselves.
    //
    // The NODE is created here rather than by VU-60: that story made the container type and nothing
    // had yet to hang from it, and a container type with no node is a container nothing can be
    // placed in. It is looked up by type under siteRoot, so a site whose editor already made one
    // keeps it.
    private async Task EnsureHeatDataPlantsAsync(Guid userKey)
    {
        IContentType? settingsType = _contentTypeService.Get(HeatDataSettingsAlias);
        IContentType? plantType = _contentTypeService.Get(HeatDataPlantAlias);
        if (settingsType is null || plantType is null)
        {
            return;
        }

        IContent? siteRoot = _contentService.GetRootContent().FirstOrDefault();
        if (siteRoot is null)
        {
            _logger.LogWarning("No siteRoot node to hang the heat data settings from - skipping the heat map's objects.");
            return;
        }

        // Both lookups go through GetPagedOfType filtered by parent, which is the same call
        // HeatDataController reads the very same nodes with, so the guard and the endpoint agree on
        // what already exists. (The bootstrapper's GetChildren helper was tried here first and
        // re-seeded on every boot: whatever it returns, it is not the set the endpoint reads, and a
        // guard that checks a different set than the writer writes is worse than no guard at all.)
        IContent? settings = _contentService.GetPagedOfType(settingsType.Id, 0, 10, out _, null!, null)
            .FirstOrDefault(c => c.ParentId == siteRoot.Id && !c.Trashed);

        if (settings is null)
        {
            IContent created = _contentService.Create("Heat Data Settings", siteRoot.Id, HeatDataSettingsAlias);
            _contentService.Save(created);
            await ContentTypeEnsure.PublishAsync(created, _contentPublishingService, _logger);
            settings = created;
            _logger.LogInformation("Created the heat data settings container under siteRoot.");
        }

        List<IContent> plants = _contentService.GetPagedOfType(plantType.Id, 0, 500, out _, null!, null)
            .Where(c => c.ParentId == settings.Id && !c.Trashed)
            .ToList();

        // Keyed on key, not on name: key is the field the app matches on and the one a move in the
        // backoffice leaves alone, while the name is free to change. A second run therefore finds
        // every object already there and writes nothing - which is the whole of AC2: no 32nd object,
        // and no change to an existing one.
        int seeded = 0;

        foreach (HeatDataPlant plant in HeatDataPlantSeed.Plants)
        {
            if (plants.Any(c => string.Equals(c.GetValue<string>("key"), plant.Key, StringComparison.Ordinal)))
            {
                continue;
            }

            IContent node = _contentService.Create(plant.Title, settings.Id, HeatDataPlantAlias);

            node.SetValue("key", plant.Key);
            node.SetValue("title", plant.Title);
            node.SetValue("text", plant.Text);

            // Stored in the Multi URL Picker's own editor shape: a JSON array of {url, name, target}, camelCase
            // because that is what the backoffice's property editor saves. Writing that shape - rather
            // than serialising Umbraco's Link model, which emits PascalCase as plain System.Text.Json
            // does - is what makes a seeded link and an editor-picked one the same data.
            if (plant.Link is not null)
            {
                node.SetValue(
                    "link",
                    JsonSerializer.Serialize(new[] { new { url = plant.Link.Src, name = plant.Link.Text, target = plant.Link.Target } }));
            }

            node.SetValue("posX", plant.PosX);
            node.SetValue("posY", plant.PosY);
            node.SetValue("backgroundColor", plant.BackgroundColor);
            node.SetValue("borderColor", plant.BorderColor);
            node.SetValue("type", plant.Type);
            node.SetValue("showOnGraph", plant.ShowOnGraph);
            node.SetValue("showOnGraphLegend", plant.ShowOnGraphLegend);

            _contentService.Save(node);
            await ContentTypeEnsure.PublishAsync(node, _contentPublishingService, _logger);

            plants.Add(node);
            seeded++;
        }

        if (seeded > 0)
        {
            _logger.LogInformation("Seeded {Seeded} heat map object(s) under the heat data settings container.", seeded);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Heat data legend value mappings (VU-62)
    // ---------------------------------------------------------------------------------------------

    // The type a single legend entry is: a sensor key with the label, units, sort order and chart
    // colours the chart and its legend render. A child of the settings container, exactly as a map
    // object is.
    //
    // Deliberately invariant, as the map objects are: a mapping is configuration, not content, and
    // is the same in both languages.
    private async Task EnsureHeatDataValueMappingTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get(HeatDataValueMappingAlias);
        if (existing is not null)
        {
            return;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? integer = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Integer", "Umbraco.Integer");
        IDataType? trueFalse = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Truefalse", "Umbraco.TrueFalse");

        if (textstring is null || integer is null || trueFalse is null)
        {
            _logger.LogWarning("Could not resolve every data type the legend's value mappings need - skipping {Alias}.", HeatDataValueMappingAlias);
            return;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };

        // key is the join to the live data[] values (BE-VL-AFFALD-EF, DAP-VEKS-FORBRUG-EFF, TOTAL),
        // so it is mandatory and its description says what breaks if it is changed: the live values
        // stop matching and the chart silently drops the series.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "key")
            {
                Name = "Key",
                Mandatory = true,
                Description = "The sensor key from the live data feed. Changing it stops this mapping matching its live values.",
            });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "title") { Name = "Title" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "units") { Name = "Units" });

        // An integer, because the live API emits a number and the chart sorts on it. The live values
        // repeat - three entries share 0 and two share 2 - and that is the live order, so nothing
        // here normalises it.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, integer, "sortOrder") { Name = "Sort order" });

        // Plain text boxes, not colour pickers: the live values are rgba() strings and hex strings
        // side by side, and a picker would reformat one of the two.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "backgroundColor") { Name = "Background colour" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "borderColor") { Name = "Border colour" });

        // What the chart draws and what its legend lists.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, trueFalse, "showOnGraph") { Name = "Show on graph" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, trueFalse, "showOnGraphLegend") { Name = "Show on graph legend" });

        // Carried from the Sitecore template, and NOT emitted by the endpoint. It is absent from the
        // live API's response, so seeding it from the live data would be inventing a value, and the
        // story is explicit that exposing it is out of scope: the app has never seen it, and adding
        // it to the payload changes a shape the app depends on. Whether it is dead or used by
        // something outside this app is a question for whoever owns the Sitecore side.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, trueFalse, "addToProductionSummary")
            {
                Name = "Add to production summary",
                Description = "Migrated from Sitecore. Not used by the heat-data app and not part of the API response.",
            });

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService,
            _logger,
            new ContentType(_shortStringHelper, -1)
            {
                Alias = HeatDataValueMappingAlias,
                Name = "Heat Data Value Mapping (Varmelast)",
                Icon = "icon-chart",
                AllowedAsRoot = false,
                PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
            },
            userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the {Alias} content type.", HeatDataValueMappingAlias);
        }

        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, HeatDataValueMappingAlias, HeatDataSettingsAlias, userKey);
    }

    // The legend's 16 value mappings, as children of the heat data settings container.
    //
    // The container is only FOUND here, never created: EnsureHeatDataPlantsAsync runs immediately
    // before this and creates it, so a missing container means that step was skipped on purpose (no
    // siteRoot, no resolved data types) and creating a second one here would be the wrong response.
    private async Task EnsureHeatDataValueMappingsAsync(Guid userKey)
    {
        IContentType? settingsType = _contentTypeService.Get(HeatDataSettingsAlias);
        IContentType? mappingType = _contentTypeService.Get(HeatDataValueMappingAlias);
        if (settingsType is null || mappingType is null)
        {
            return;
        }

        IContent? siteRoot = _contentService.GetRootContent().FirstOrDefault();
        if (siteRoot is null)
        {
            _logger.LogWarning("No siteRoot node to hang the heat data settings from - skipping the legend's value mappings.");
            return;
        }

        // Same read as the endpoint's and the plants' guard, for the same reason: the guard and the
        // writer have to agree on what already exists.
        IContent? settings = _contentService.GetPagedOfType(settingsType.Id, 0, 10, out _, null!, null)
            .FirstOrDefault(c => c.ParentId == siteRoot.Id && !c.Trashed);

        if (settings is null)
        {
            _logger.LogWarning("No heat data settings container to hang the legend's value mappings from - skipping them.");
            return;
        }

        List<IContent> mappings = _contentService.GetPagedOfType(mappingType.Id, 0, 500, out _, null!, null)
            .Where(c => c.ParentId == settings.Id && !c.Trashed)
            .ToList();

        // Keyed on key, as the map objects are. A re-run finds every mapping and writes nothing.
        int seeded = 0;

        foreach (HeatDataValueMapping mapping in HeatDataValueMappingSeed.Mappings)
        {
            if (mappings.Any(c => string.Equals(c.GetValue<string>("key"), mapping.Key, StringComparison.Ordinal)))
            {
                continue;
            }

            IContent node = _contentService.Create(mapping.Title, settings.Id, HeatDataValueMappingAlias);

            node.SetValue("key", mapping.Key);
            node.SetValue("title", mapping.Title);
            node.SetValue("units", mapping.Units);
            node.SetValue("sortOrder", mapping.SortOrder);
            node.SetValue("backgroundColor", mapping.BackgroundColor);
            node.SetValue("borderColor", mapping.BorderColor);
            node.SetValue("showOnGraph", mapping.ShowOnGraph);
            node.SetValue("showOnGraphLegend", mapping.ShowOnGraphLegend);

            _contentService.Save(node);
            await ContentTypeEnsure.PublishAsync(node, _contentPublishingService, _logger);

            mappings.Add(node);
            seeded++;
        }

        if (seeded > 0)
        {
            _logger.LogInformation("Seeded {Seeded} legend value mapping(s) under the heat data settings container.", seeded);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Heat data dictionary (VU-63)
    // ---------------------------------------------------------------------------------------------

    // The element type a single legend.plantTitle entry is: a title, a background and the flag that
    // says whether it renders as one of the small map pins or one of the three full-size legend
    // entries. An ELEMENT type, because these entries only exist inside the dictionary's list.
    private async Task<IContentType?> EnsureHeatDataPlantTitleElementTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get(HeatDataPlantTitleAlias);
        if (existing is not null)
        {
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? trueFalse = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Truefalse", "Umbraco.TrueFalse");

        if (textstring is null || trueFalse is null)
        {
            _logger.LogWarning("Could not resolve the Textstring/Truefalse data types - skipping {Alias}.", HeatDataPlantTitleAlias);
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "title") { Name = "Title" });

        // Text, not a colour picker: the live values are colour NAMES for the three full-size entries
        // and HEX for the seven small ones, and a picker would reformat one of the two forms the map
        // reads.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "background") { Name = "Background" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, trueFalse, "isSmall") { Name = "Small (map only)" });

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService,
            _logger,
            new ContentType(_shortStringHelper, -1)
            {
                Alias = HeatDataPlantTitleAlias,
                Name = "Heat Data Plant Title (Varmelast)",
                Icon = "icon-flag",
                IsElement = true,
                AllowedAsRoot = false,
                PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
            },
            userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the {Alias} element type.", HeatDataPlantTitleAlias);
        }

        return created;
    }

    // The dictionary itself: one node holding all 25 strings the app displays, tabbed exactly as the
    // live response groups them, plus the one list field.
    //
    // Culture-variant, unlike the map objects and the legend's value mappings: those are map geometry
    // and configuration, identical in both languages, while this is text an editor will translate.
    private async Task EnsureHeatDataDictionaryTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get(HeatDataDictionaryAlias);
        if (existing is not null)
        {
            return;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? richText = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Rich Text Editor", "Umbraco.RichText");

        if (textstring is null || richText is null)
        {
            _logger.LogWarning("Could not resolve the Textstring/Rich Text data types - skipping {Alias}.", HeatDataDictionaryAlias);
            return;
        }

        // Created before the dictionary type, because the block-list property's configuration names
        // the element type it may hold.
        IContentType? plantTitleType = await EnsureHeatDataPlantTitleElementTypeAsync(userKey);
        if (plantTitleType is null)
        {
            _logger.LogWarning("No heat data plant title element type - skipping {Alias}.", HeatDataDictionaryAlias);
            return;
        }

        IDataType? plantTitleList = await ContentTypeEnsure.EnsureBlockListDataTypeAsync(
            _dataTypeService,
            _propertyEditors,
            _configurationEditorJsonSerializer,
            _logger,
            "Heat Data Plant Titles",
            userKey,
            plantTitleType.Key);
        if (plantTitleList is null)
        {
            _logger.LogWarning("Could not resolve the block list data type - skipping {Alias}.", HeatDataDictionaryAlias);
            return;
        }

        // One tab per group in the live response, so an editor sees the structure the API emits.
        // (alias, name, rich text) in the live response's own order within each group.
        (string Alias, string Name, bool Rich)[] header =
        {
            ("headerView", "View", false),
            ("headerMapView", "Map view", false),
            ("headerHistoricalDataView", "Historical data view", false),
            ("headerInfo", "Info", false),
            ("headerInfoText", "Info text", true),
        };
        (string Alias, string Name, bool Rich)[] mobileHeader =
        {
            ("mobileHeaderInfo", "Info", false),
            ("mobileHeaderInfoText", "Info text", true),
        };
        (string Alias, string Name, bool Rich)[] legend =
        {
            ("legendLinesTitle", "Lines title", false),
            ("legendInfoPanelLinkTitle", "Info panel link title", false),
            ("legendInfoPanelTitle", "Info panel title", false),
            ("legendInfoPanelText", "Info panel text", true),
            ("legendInfoPanelShortText", "Info panel short text", false),
            ("legendDataUpdatedPrefix", "Data updated prefix", false),
            ("legendConsumption", "Consumption", false),
        };
        (string Alias, string Name, bool Rich)[] production =
        {
            ("productionTitle", "Title", false),
            ("productionTotal", "Total", false),
            ("productionExplanation", "Explanation", false),
        };
        (string Alias, string Name, bool Rich)[] localProduction =
        {
            ("localProductionTitle", "Title", false),
        };
        (string Alias, string Name, bool Rich)[] accumulator =
        {
            ("accumulatorTitle", "Title", false),
            ("accumulatorIncreasing", "Increasing", true),
            ("accumulatorDecreasing", "Decreasing", true),
        };
        (string Alias, string Name, bool Rich)[] datePicker =
        {
            ("datePickerTitle", "Title", false),
            ("datePickerSelectDate", "Select date", false),
            ("datePickerFrom", "From", false),
            ("datePickerTo", "To", false),
        };

        var groups = new List<PropertyGroup>();
        void AddTab(string name, (string Alias, string Name, bool Rich)[] properties)
        {
            var group = new PropertyGroup(isPublishing: true) { Name = name, Alias = name, Type = PropertyGroupType.Tab };
            foreach ((string alias, string label, bool rich) in properties)
            {
                // Rich text for the five values that carry markup: the app renders them as markup,
                // so they must be stored as markup and emitted verbatim.
                group.PropertyTypes!.Add(
                    new PropertyType(_shortStringHelper, rich ? richText : textstring, alias) { Name = label });
            }

            groups.Add(group);
        }

        AddTab("Header", header);
        AddTab("Mobile header", mobileHeader);
        AddTab("Legend", legend);
        AddTab("Production", production);
        AddTab("Local production", localProduction);
        AddTab("Accumulator", accumulator);
        AddTab("Date picker", datePicker);

        // The one field that is not a flat string, and the reason a dictionary-item store would not
        // do: this is a list of objects, and a Block List is the structure Umbraco already has for
        // one - an editor can add, remove and reorder entries, which ten numeric-suffixed dictionary
        // keys could not.
        var legendTab = groups.First(g => g.Alias == "Legend");
        legendTab.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, plantTitleList, "plantTitle")
            {
                Name = "Plant titles",
                Description = "The map legend's entries. background is a colour name for the full-size entries and a hex for the small map-only ones.",
            });

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService,
            _logger,
            new ContentType(_shortStringHelper, -1)
            {
                Alias = HeatDataDictionaryAlias,
                Name = "Heat Data Dictionary (Varmelast)",
                Icon = "icon-document",
                AllowedAsRoot = false,
                PropertyGroups = new PropertyGroupCollection(groups),
            },
            userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the {Alias} content type.", HeatDataDictionaryAlias);
        }

        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, HeatDataDictionaryAlias, HeatDataSettingsAlias, userKey);
    }

    // The dictionary node, under the heat data settings container, seeded with every string for the
    // da culture.
    //
    // One node, not one per string: the response is one JSON document and an editor thinks of it as
    // one thing, so the node is created once with everything in it and is never touched again - a
    // second run finds it and returns, because an editor's edits are the source of truth from then on.
    private async Task EnsureHeatDataDictionaryNodeAsync(Guid userKey)
    {
        IContentType? dictionaryType = _contentTypeService.Get(HeatDataDictionaryAlias);
        IContentType? settingsType = _contentTypeService.Get(HeatDataSettingsAlias);
        IContentType? plantTitleType = _contentTypeService.Get(HeatDataPlantTitleAlias);
        if (dictionaryType is null || settingsType is null || plantTitleType is null)
        {
            return;
        }

        IContent? siteRoot = _contentService.GetRootContent().FirstOrDefault(c => c.ContentType.Alias == SiteRootAlias);
        if (siteRoot is null)
        {
            _logger.LogWarning("No siteRoot node to hang the heat data dictionary from - skipping it.");
            return;
        }

        IContent? settings = _contentService.GetPagedOfType(settingsType.Id, 0, 10, out _, null!, null)
            .FirstOrDefault(c => c.ParentId == siteRoot.Id && !c.Trashed);
        if (settings is null)
        {
            _logger.LogWarning("No heat data settings container to hang the dictionary from - skipping it.");
            return;
        }

        IContent? existing = _contentService.GetPagedOfType(dictionaryType.Id, 0, 10, out _, null!, null)
            .FirstOrDefault(c => c.ParentId == settings.Id && !c.Trashed);
        if (existing is not null)
        {
            // Already seeded (or already edited). Nothing to do, and nothing to rewrite: this is the
            // one heat-data collection that is a single node rather than a list of them, so its
            // idempotency is simply "exists".
            return;
        }

        // da, explicitly: the type is culture-variant, and a SetValue without a culture throws
        // "Variation <null>,<null> is not supported by the property type" - the same trap the
        // navigation heal documents. The live site serves Danish, and an English translation of every
        // string is a separate content task, not this story's.
        const string culture = "da";

        IContent node = _contentService.Create("Heat Data Dictionary", settings.Id, HeatDataDictionaryAlias);

        // The name per culture, as well as the values. A culture-variant node's display name is a
        // culture name, and Umbraco's own save sanitises the invariant one away - without this the
        // save fails with "Cannot save content with an empty name", which is the one error message
        // in this project that says nothing about cultures.
        node.SetCultureName("Heat Data Dictionary", culture);

        foreach (HeatDataDictionaryValue value in HeatDataDictionarySeed.Values)
        {
            node.SetValue(value.Alias, value.Value, culture);
        }

        node.SetValue("plantTitle", BuildPlantTitleValue(plantTitleType), culture);

        _contentService.Save(node);

        // Published per culture, not with an empty list: an empty culture list publishes zero
        // cultures and still reports Success, which would leave a seeded dictionary that only
        // exists as a draft.
        var cultures = new List<CulturePublishScheduleModel> { new() { Culture = culture } };
        Attempt<ContentPublishingResult, ContentPublishingOperationStatus> publishAttempt =
            await _contentPublishingService.PublishAsync(node.Key, cultures, userKey);

        if (publishAttempt.Success)
        {
            _logger.LogInformation(
                "Seeded the heat data dictionary with {Values} value(s) and {PlantTitles} plant title(s) for the {Culture} culture.",
                HeatDataDictionarySeed.Values.Length,
                HeatDataDictionarySeed.PlantTitle.Length,
                culture);
        }
        else
        {
            _logger.LogWarning("Failed to publish the heat data dictionary: {Status}", publishAttempt.Status);
        }
    }

    // The block list's own editor value, built by hand: a layout entry per item, and each item's
    // values under contentData against the element type's key. Built as JSON rather than through
    // BlockListValue because its constructor takes published-content models, which do not exist for
    // a node that has not been published yet.
    private static string BuildPlantTitleValue(IContentType plantTitleType)
    {
        var layout = new List<Dictionary<string, object?>>();
        var contentData = new List<Dictionary<string, object?>>();

        foreach (HeatDataDictionaryPlantTitle entry in HeatDataDictionarySeed.PlantTitle)
        {
            Guid contentKey = Guid.NewGuid();

            layout.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["contentKey"] = contentKey.ToString(),
                ["settingsKey"] = null,
            });

            contentData.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["contentKey"] = contentKey.ToString(),
                ["contentTypeKey"] = plantTitleType.Key.ToString(),
                ["title"] = entry.Title,
                ["background"] = entry.Background,
                ["isSmall"] = entry.IsSmall,
            });
        }

        return JsonSerializer.Serialize(new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["layout"] = new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["Umbraco.BlockList"] = layout,
            },
            ["contentData"] = contentData,
            ["settingsData"] = Array.Empty<object>(),
        });
    }

    // ---------------------------------------------------------------------------------------------
    // Split Box (VU-30)
    // ---------------------------------------------------------------------------------------------

    // The section wrapper. Its only property is the source's --padding-bottom modifier, which the live
    // home page applies to the quarter box; the column count still comes from how many children it
    // has (2 -> half/half, 4 -> quarters), which is what the source's three separate HTML files
    // actually are (see the story).
    private async Task<IContentType?> EnsureSplitBoxComponentTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastSplitBoxComponent");

        // The children are ensured below, NOT inside a create-only block: an install whose section
        // already exists must still get them, because that is the only path that heals a property onto
        // them. Returning early here on an existing section is what kept columnWidth off the two
        // child types after this story - the section existed, so neither child method ever ran.
        // The source's --padding-bottom modifier. Checked the live site's own markup and stylesheet
        // for this: the quarter box carries it, so unlike a modifier nothing uses, this one is real.
        IDataType? trueFalse = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Truefalse", "Umbraco.TrueFalse");

        if (existing is null)
        {
            var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
            if (trueFalse is not null)
            {
                propertyGroup.PropertyTypes!.Add(
                    new PropertyType(_shortStringHelper, trueFalse, "addBottomPadding") { Name = "Add bottom padding" });
            }

            existing = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = "varmelastSplitBoxComponent",
                    Name = "Split Box (Varmelast)",
                    Icon = "icon-layout",
                    AllowedAsRoot = false,
                    PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
                },
                userKey);

            if (existing is null)
            {
                return null;
            }

            _logger.LogInformation("Created the varmelastSplitBoxComponent content type.");
        }
        else if (trueFalse is not null)
        {
            // Heal the checkbox onto a section that already exists. addBottomPadding is
            // defined in the create block above and nowhere else, so an install whose split box
            // predates it never gets the option - which is exactly what happened here: the live
            // quarter row carries --padding-bottom, but this type has no property to drive it.
              //
              // createGroupIfMissing, because this install's split box predates the "Content" group
              // too: the type was created before it had any properties at all, so the group the create
              // path makes above has never existed here, and the heal bails without it.
            await ContentTypeEnsure.EnsureContentTypePropertyAsync(
                _contentTypeService, _shortStringHelper, _logger, existing,
                "content", "addBottomPadding", "Add bottom padding", trueFalse, userKey,
                groupName: "Content", createGroupIfMissing: true);
        }

        IContentType? mediaBoxType = await EnsureSplitMediaBoxComponentTypeAsync(userKey);
        if (mediaBoxType is not null)
        {
            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
                _contentTypeService, _logger, existing, mediaBoxType.Alias, userKey);
        }

        IContentType? factBoxType = await EnsureFactBoxComponentTypeAsync(userKey);
        if (factBoxType is not null)
        {
            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
                _contentTypeService, _logger, existing, factBoxType.Alias, userKey);
        }

        return existing;
    }

    // The source's split-media-box: a white card with an optional image above, and a label, heading,
    // text and link list inside. The three background variants are a dropdown, matching the source's
    // --secondary / --tertiary modifiers.
    private async Task<IContentType?> EnsureSplitMediaBoxComponentTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastSplitMediaBoxComponent");
        if (existing is not null)
        {
            // See the fact box below for why this heals rather than only defining on create.
            await EnsureSplitBoxColumnWidthAsync(existing, userKey);
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");
        IDataType? link = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Multi URL Picker", "Umbraco.MultiUrlPicker");

        if (textstring is null || textarea is null)
        {
            _logger.LogWarning("Could not resolve the Textstring/Textarea data types - skipping varmelastSplitMediaBoxComponent.");
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, mediaPicker ?? textstring, "image") { Name = "Image (optional - the header)" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "label") { Name = "Label (small, uppercase - optional)" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading", Mandatory = true });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textarea, "bodyText") { Name = "Body Text" });
        if (link is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, link, "links") { Name = "Links" });

            // The source's __footer, a single link pinned to the card's bottom edge. The live home page
            // uses it exactly that way - the "Interaktivt oversigtskort" card carries a footer link and
            // no link list at all.
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, link, "footerLink") { Name = "Footer Link (pinned to the bottom)" });
        }

        // Which column this box occupies. The live row is a real 12-column Foundation grid with per-child
        // spans - the quarter row is large-6 medium-12 / large-3 medium-6 / large-3 medium-6 - so the span
        // belongs on the child, not on the section. One shared data type serves both child box types, so
        // an editor sees the same list for either and the two cannot drift.
        string[] columnWidthOptions =
        [
            "large-3 medium-6",  // quarter: four across
            "large-4 medium-6",  // third: three across
            "large-6 medium-6",  // half: two across, and the default
            "large-6 medium-12", // half on desktop but full on tablet: the quarter row's first box
            "large-8 medium-12", // two thirds
            "large-12 medium-12" // full width
        ];
        IDataType? columnWidthType = await ContentTypeEnsure.EnsureValueListDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, _logger,
            "Split Box Column Width", "Umbraco.DropDown.Flexible",
            columnWidthOptions, multiple: false, userKey);

        if (columnWidthType is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, columnWidthType, "columnWidth")
                {
                    Name = "Column width",
                });
        }

        // The source's --secondary / --tertiary modifiers, as an explicit choice rather than three
        // near-identical content types.
        string[] backgroundOptions = ["white", "secondary", "tertiary"];
        IDataType? backgroundType = await ContentTypeEnsure.EnsureValueListDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, _logger,
            "Split Media Box Background", "Umbraco.DropDown.Flexible",
            backgroundOptions, multiple: false, userKey);

        if (backgroundType is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, backgroundType, "background")
                {
                    Name = "Background",
                });
        }

        var componentType = new ContentType(_shortStringHelper, -1)
        {
            Alias = "varmelastSplitMediaBoxComponent",
            Name = "Split Media Box (Varmelast)",
            Icon = "icon-package",
            AllowedAsRoot = false,
            PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
        };

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService, _logger, componentType, userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the varmelastSplitMediaBoxComponent content type.");
        }

        return created;
    }

    // The source's fact-box: a heading, a sub-heading and a link list, no card treatment.
    private async Task<IContentType?> EnsureFactBoxComponentTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastFactBoxComponent");
        if (existing is not null)
        {
            // Heal the column-width dropdown onto a type seeded before it existed, for the same
            // reason the key-figures icons are healed: the create path is otherwise the only place
            // the property is defined, and an existing type would never gain it.
            await EnsureSplitBoxColumnWidthAsync(existing, userKey);
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? link = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Multi URL Picker", "Umbraco.MultiUrlPicker");

        if (textstring is null)
        {
            _logger.LogWarning("Could not resolve the Textstring data type - skipping varmelastFactBoxComponent.");
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading", Mandatory = true });
        // The source's h5, the line under the heading (the phone number in the live markup).
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "subheading") { Name = "Sub-heading (optional)" });
        if (link is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, link, "links") { Name = "Links" });
        }

        // The same column-width dropdown the media box uses, so a fact box and a media box in the
        // same row are sized by one shared list rather than two that can drift.
        IDataType? columnWidthType = await ContentTypeEnsure.EnsureValueListDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, _logger,
            "Split Box Column Width", "Umbraco.DropDown.Flexible",
            ["large-3 medium-6", "large-4 medium-6", "large-6 medium-6", "large-6 medium-12", "large-8 medium-12", "large-12 medium-12"],
            multiple: false, userKey);

        if (columnWidthType is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, columnWidthType, "columnWidth")
                {
                    Name = "Column width",
                });
        }

        var componentType = new ContentType(_shortStringHelper, -1)
        {
            Alias = "varmelastFactBoxComponent",
            Name = "Fact Box (Varmelast)",
            Icon = "icon-document",
            AllowedAsRoot = false,
            PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
        };

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService, _logger, componentType, userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the varmelastFactBoxComponent content type.");
        }

        return created;
    }

    // Adds the column-width dropdown to an existing split-box child type. Idempotent:
    // EnsureContentTypePropertyAsync returns early for a property that is already there, so this only
    // does work on an install that predates the dropdown.
    private async Task EnsureSplitBoxColumnWidthAsync(IContentType childType, Guid userKey)
    {
        IDataType? columnWidthType = await ContentTypeEnsure.EnsureValueListDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, _logger,
            "Split Box Column Width", "Umbraco.DropDown.Flexible",
            ["large-3 medium-6", "large-4 medium-6", "large-6 medium-6", "large-6 medium-12", "large-8 medium-12", "large-12 medium-12"],
            multiple: false, userKey);

        if (columnWidthType is null)
        {
            _logger.LogWarning("Could not resolve the Split Box Column Width data type - skipping the column-width property.");
            return;
        }

        await ContentTypeEnsure.EnsureContentTypePropertyAsync(
            _contentTypeService, _shortStringHelper, _logger, childType,
            "content", "columnWidth", "Column width", columnWidthType, userKey);
    }

    // ---------------------------------------------------------------------------------------------
    // Split Text Box (VU-31)
    // ---------------------------------------------------------------------------------------------

    // The source's split-text-box: a white text card beside an image. The source ships two files,
    // split-text-box.html (image left) and split-text-box--padding-bottom.html (text left, plus the
    // padding modifier). Both put the image first at small, so the only real axis is which side the
    // text sits on above the small breakpoint - which is the dropdown, not two content types.
    private async Task<IContentType?> EnsureSplitTextBoxComponentTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastSplitTextBoxComponent");
        if (existing is not null)
        {
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");
        IDataType? link = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Multi URL Picker", "Umbraco.MultiUrlPicker");

        if (textstring is null || textarea is null)
        {
            _logger.LogWarning("Could not resolve the Textstring/Textarea data types - skipping varmelastSplitTextBoxComponent.");
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
        // The source's <small>, uppercase.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "label") { Name = "Label (small, uppercase - optional)" });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading", Mandatory = true });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textarea, "bodyText") { Name = "Body Text" });
        if (link is not null)
        {
            // The source's read-more link, one of them rather than a list.
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, link, "link") { Name = "Link (read more)" });
        }

        // The image is used twice: as the cell's cover background above the small breakpoint, and as
        // a plain <img> below it, where the source kills the background and shows the same picture.
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, mediaPicker ?? textstring, "image") { Name = "Image" });

        // The source's --padding-bottom modifier, used by split-text-box--padding-bottom.html.
        IDataType? trueFalse = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Truefalse", "Umbraco.TrueFalse");
        if (trueFalse is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, trueFalse, "addBottomPadding") { Name = "Add bottom padding" });
        }

        // Which side the text sits on. The image always comes first at small in both source files,
        // so this only applies above it, and blank falls back to image-left (split-text-box.html).
        IDataType? textSideType = await ContentTypeEnsure.EnsureValueListDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, _logger,
            "Split Text Box Text Side", "Umbraco.DropDown.Flexible",
            ["image-left", "text-left"], multiple: false, userKey);

        if (textSideType is not null)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textSideType, "textSide")
                {
                    Name = "Text side",
                });
        }

        var componentType = new ContentType(_shortStringHelper, -1)
        {
            Alias = "varmelastSplitTextBoxComponent",
            Name = "Split Text Box (Varmelast)",
            Icon = "icon-document",
            AllowedAsRoot = false,
            PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
        };

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService, _logger, componentType, userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the varmelastSplitTextBoxComponent content type.");
        }

        return created;
    }

    // Key Figures (VU-32): a heading, a short intro and up to three big-number figures - the
    // live site's "Nogletal" section. Three fixed property pairs rather than
    // a Block List, because the live site has exactly three and every property here uses only data
    // types the Hero already resolves.
    // shortcut: fixed to three figures, switch to a Block List of an element type when a page needs
    // a different count.
    private const int KeyFigureCount = 3;

    private async Task<IContentType?> EnsureKeyFiguresComponentTypeAsync(Guid userKey)
    {
        IContentType? existing = _contentTypeService.Get("varmelastKeyFiguresComponent");
        if (existing is not null)
        {
            // Heal the icons onto a type seeded before they existed. An Ensure* that returns early
            // on an existing type would leave an install permanently without the icon properties,
            // because the create path is the only place they are defined.
            await EnsureKeyFigureIconsAsync(existing, userKey);
            return existing;
        }

        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");

        if (textstring is null || textarea is null)
        {
            _logger.LogWarning("Could not resolve the Textstring/Textarea data types - skipping varmelastKeyFiguresComponent.");
            return null;
        }

        var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Key Figures", Alias = "keyFigures" };
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading", Mandatory = true });
        propertyGroup.PropertyTypes!.Add(
            new PropertyType(_shortStringHelper, textarea, "introText") { Name = "Intro Text" });

        for (int i = 1; i <= KeyFigureCount; i++)
        {
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textstring, $"figure{i}Value") { Name = $"Figure {i} Value" });
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textstring, $"figure{i}Label") { Name = $"Figure {i} Label" });

            // The source's __item-icon, the SVG above each figure (people.svg, atom.svg, map.svg on the
            // live home page). The first pass skipped it on the assumption the live figures were number
            // and caption only; the live markup and its stylesheet both carry the icon, so it is a
            // property. Optional - a card without one simply has no icon slot.
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, mediaPicker ?? textstring, $"figure{i}Icon") { Name = $"Figure {i} Icon (svg)" });
        }

        var componentType = new ContentType(_shortStringHelper, -1)
        {
            Alias = "varmelastKeyFiguresComponent",
            Name = "Key Figures (Varmelast)",
            Icon = "icon-calculator",
            AllowedAsRoot = false,
            PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
        };

        IContentType? created = await ContentTypeEnsure.CreateContentTypeAsync(
            _contentTypeService, _logger, componentType, userKey);

        if (created is not null)
        {
            _logger.LogInformation("Created the varmelastKeyFiguresComponent content type.");
        }

        return created;
    }

    // Adds the figure icon properties to an existing key-figures type. Idempotent: EnsureContentTypePropertyAsync
    // returns early for a property that is already there, so this is a no-op on every boot after the first
    // and only does work on an install that predates the icons.
    private async Task EnsureKeyFigureIconsAsync(IContentType keyFiguresType, Guid userKey)
    {
        IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");

        if (mediaPicker is null)
        {
            _logger.LogWarning("Could not resolve the Media Picker data type - skipping the key-figures icon properties.");
            return;
        }

        for (int i = 1; i <= KeyFigureCount; i++)
        {
            await ContentTypeEnsure.EnsureContentTypePropertyAsync(
                _contentTypeService, _shortStringHelper, _logger, keyFiguresType,
                "keyFigures", $"figure{i}Icon", $"Figure {i} Icon (svg)", mediaPicker, userKey);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Meta data (VU-2)
    // ---------------------------------------------------------------------------------------------

    // The "Meta" tab > "Meta Data" group (Meta Title / Meta Keywords / Meta Description / Meta
    // Robots) on every page-like type. Keyed off the metaTitle property alias, so an install whose
    // homePage already has a Meta Data tab is left alone rather than getting a second, duplicate one.
    //
    // Runs for EVERY page-like type on every boot, not only the ones this bootstrapper created: that
    // is what makes the tab self-heal if an editor deletes it by hand.

    // Culture variants (VU-7): make every type in CultureVariantAliases vary by language, so an editor
    // can hold more than one language version of a page.
    //
    // Danish is the default language and English was seeded alongside it (VU-6), but a type only
    // offers the language toggle when its Variations says Culture - left at None, the languages exist
    // and nothing can use them, which is exactly the state this fixes.
    //
    // Run on every boot rather than only on create, for the same reason the property heals are: an
    // install whose types predate this change would otherwise never gain the toggle, because every
    // Ensure*Create* returns early on a type that already exists.
    private async Task EnsureCultureVariantsAsync(Guid userKey)
    {
        foreach (string alias in CultureVariantAliases)
        {
            // Re-resolved per alias: the helper saves the type each time, so a copy held from the
            // previous iteration predates that save.
            IContentType? type = _contentTypeService.Get(alias);
            if (type is null)
            {
                continue;
            }

            if (type.Variations == ContentVariation.Culture)
            {
                continue;
            }

            type.Variations = ContentVariation.Culture;
            Attempt<ContentTypeOperationStatus> attempt = await _contentTypeService.UpdateAsync(type, userKey);
            if (!attempt.Success)
            {
                _logger.LogWarning("Failed to enable culture variants on {Alias}: {Status}", alias, attempt.Result);
            }
        }
    }

    // Property-level variants (VU-7). A culture-variant TYPE is only half the mechanism: every
    // property has its own Variations, and one left at None is stored once and shared by every
    // culture. That is why editing the Danish version also changed the English one - the types said
    // Culture, every property underneath said None.
    private async Task EnsureCultureVariantPropertiesAsync(Guid userKey)
    {
        // Structural properties stay invariant, and both for the same reason: they describe the tree
        // rather than the language. The two component pickers point at a node tree that exists once,
        // and metaRobots drives the "inherit" ancestor walk in EffectiveMetaRobots.
        string[] invariantAliases = ["components", "globalComponents", "metaRobots"];

        foreach (string alias in CultureVariantAliases)
        {
            IContentType? type = _contentTypeService.Get(alias);
            if (type is null || type.Variations != ContentVariation.Culture)
            {
                continue;
            }

            bool changed = false;
            foreach (IPropertyType property in type.PropertyTypes)
            {
                if (invariantAliases.Contains(property.Alias, StringComparer.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (property.Variations == ContentVariation.Culture)
                {
                    continue;
                }

                property.Variations = ContentVariation.Culture;
                changed = true;
            }

            if (!changed)
            {
                continue;
            }

            Attempt<ContentTypeOperationStatus> attempt = await _contentTypeService.UpdateAsync(type, userKey);
            if (!attempt.Success)
            {
                _logger.LogWarning("Failed to enable culture variants on properties of {Alias}: {Status}", alias, attempt.Result);
            }
        }
    }

    private async Task EnsureMetaDataTabsAsync(Guid userKey)
    {
        foreach (string alias in PageLikeAliases)
        {
            IContentType? contentType = _contentTypeService.Get(alias);
            if (contentType is null)
            {
                continue;
            }

            await ContentTypeEnsure.EnsureMetaDataTabAsync(
                _contentTypeService,
                _dataTypeService,
                _propertyEditors,
                _configurationEditorJsonSerializer,
                _shortStringHelper,
                _logger,
                contentType,
                MetaRobotsOptions,
                userKey);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Data types
    // ---------------------------------------------------------------------------------------------

    // The two Components pickers. Umbraco 18 registers the MultiNodeTreePicker editor's UI under
    // "Umb.PropertyEditorUi.ContentPicker" (renamed from v17's "Umb.PropertyEditorUi.MultiNodeTreePicker"),
    // so the alias is hardcoded rather than copied off whatever MNTP data type happens to exist -
    // a v17-lineage install still carries the old alias on its built-in type and would propagate
    // it, rendering "the configured property editor UI could not be found". An existing picker is
    // healed rather than duplicated, and only its UI alias - the Filter allow-list is
    // EnsureComponentPickableAsync's to own, start nodes are an editor's choice.
    private async Task EnsureComponentPickerDataTypesAsync(Guid userKey)
    {
        const string mntpEditorUiAlias = "Umb.PropertyEditorUi.ContentPicker";

        // The two generic pickers, plus one per article region. The article regions need their
        // own data types rather than the generic "Page Components Picker" reused twice: the picker's
        // Filter is what decides which components an editor may drop into that column, and a single
        // shared picker would let a Hero into a sidebar (VU-42).
        foreach (string name in new[]
        {
            "Page Components Picker",
            "Global Components Picker",
            "Article Main Components Picker",
            "Article Sidebar Components Picker",
        })
        {
            if (await _dataTypeService.GetAsync(name) is { } existingPicker)
            {
                if (existingPicker.EditorUiAlias == mntpEditorUiAlias)
                {
                    continue;
                }

                _logger.LogInformation(
                    "Healing {Name}'s editor UI alias from {OldAlias} to {NewAlias}.",
                    name, existingPicker.EditorUiAlias, mntpEditorUiAlias);

                existingPicker.EditorUiAlias = mntpEditorUiAlias;
                Attempt<IDataType, DataTypeOperationStatus> healAttempt = await _dataTypeService.UpdateAsync(existingPicker, userKey);
                if (!healAttempt.Success)
                {
                    _logger.LogWarning("Failed to heal the {Name} data type's editor UI alias: {Status}", name, healAttempt.Status);
                }

                continue;
            }

            if (!_propertyEditors.TryGet("Umbraco.MultiNodeTreePicker", out IDataEditor? editor) || editor is null)
            {
                _logger.LogWarning("Could not resolve the Umbraco.MultiNodeTreePicker property editor - skipping the {Name} data type.", name);
                return;
            }

            var configuration = new MultiNodePickerConfiguration { Filter = string.Empty };
            IConfigurationEditor configurationEditor = editor.GetConfigurationEditor();

            var dataType = new DataType(editor, _configurationEditorJsonSerializer, -1)
            {
                Name = name,
                EditorUiAlias = mntpEditorUiAlias,
                ConfigurationData = configurationEditor.FromConfigurationObject(configuration, _configurationEditorJsonSerializer),
            };

            Attempt<IDataType, DataTypeOperationStatus> createAttempt = await _dataTypeService.CreateAsync(dataType, userKey);
            if (!createAttempt.Success)
            {
                _logger.LogWarning("Failed to create the {Name} data type: {Status}", name, createAttempt.Status);
                continue;
            }

            _logger.LogInformation("Created the {Name} data type.", name);
        }
    }

    // Being allowed under a Components folder only makes a component CREATABLE. Making it PICKABLE
    // is a second, separate gate: each picker data type carries its own content-type allow-list in
    // its Filter configuration, which the content type's allowed children never touch. Without this
    // call a component shows up as creatable-but-never-selectable.
    private async Task EnsureComponentPickableAsync(IContentType componentType, Guid userKey)
    {
        foreach (string pickerName in new[] { "Page Components Picker", "Global Components Picker" })
        {
            await EnsureComponentPickableInAsync(componentType, pickerName, userKey);
        }
    }

    // One picker at a time, because the pickers are not interchangeable: the article's two regions
    // each allow only what belongs in that column. The sidebar callout (VU-47) is the first
    // component that must NOT reach the generic pair, and it registers by calling this with the
    // sidebar picker's name instead.
    private async Task EnsureComponentPickableInAsync(IContentType componentType, string pickerName, Guid userKey)
    {
        IDataType? picker = await _dataTypeService.GetAsync(pickerName);
        if (picker?.ConfigurationObject is not MultiNodePickerConfiguration config)
        {
            _logger.LogWarning(
                "Could not resolve {PickerName} configuration - skipping the component picker filter update for {Alias}.",
                pickerName, componentType.Alias);
            return;
        }

        List<string> filterIds = (config.Filter ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => id.Trim())
            .ToList();

        string componentKey = componentType.Key.ToString();
        if (filterIds.Any(id => id.Equals(componentKey, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        filterIds.Add(componentKey);
        config.Filter = string.Join(",", filterIds);

        // ConfigurationObject is get-only on IDataType - configuration is persisted through
        // ConfigurationData (the raw dictionary form).
        IConfigurationEditor configurationEditor = picker.Editor!.GetConfigurationEditor();
        picker.ConfigurationData = configurationEditor.FromConfigurationObject(config, _configurationEditorJsonSerializer);

        Attempt<IDataType, DataTypeOperationStatus> updateAttempt = await _dataTypeService.UpdateAsync(picker, userKey);
        if (!updateAttempt.Success)
        {
            _logger.LogWarning("Failed to add {Alias} to {PickerName}'s filter: {Status}", componentType.Alias, pickerName, updateAttempt.Status);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Allowed children
    // ---------------------------------------------------------------------------------------------

    // Both directions of the allow, in one call: the PARENT (by alias) gains the child, and the
    // CHILD side stays untouched. Kept as a thin wrapper so call sites read as the doc's standard
    // does - "the parent of the component must allow the component".
    private Task EnsureChildTypeAllowedAsync(
        IContentTypeService contentTypeService,
        ILogger logger,
        IContentType? parentType,
        string childAlias,
        string parentAlias,
        Guid userKey)
    {
        IContentType? parent = parentType ?? contentTypeService.Get(parentAlias);
        if (parent is null)
        {
            return Task.CompletedTask;
        }

        return ContentTypeEnsure.EnsureChildTypeAllowedAsync(contentTypeService, logger, parent, childAlias, userKey);
    }

    private bool ThemeExists(string themeFolderName) => _environment.ThemeExists(themeFolderName);

    // ---------------------------------------------------------------------------------------------
    // Content nodes
    // ---------------------------------------------------------------------------------------------

    // One content tree per site, exactly the shape in doc section 2:
    //
    //   siteRoot
    //   +-- homePage
    //   |   +-- pageComponentsFolder  (per page)
    //   |   +-- notFoundPage
    //   +-- globalComponentsFolder  (per site)
    //   +-- every component type, creatable under either folder
    //
    // Nodes are created by code, not by hand in the backoffice, so a fresh clone reproduces the
    // same tree (doc section 7). Everything is matched by content-type alias, so an editor's own
    // differently-named instance is reused rather than duplicated.
    private async Task EnsureSiteContentNodesAsync(int? homeTemplateId, int? notFoundTemplateId, Guid userKey)
    {
        IContentType? siteRootType = _contentTypeService.Get(SiteRootAlias);
        IContentType? homePageType = _contentTypeService.Get(HomePageAlias);
        if (siteRootType is null || homePageType is null)
        {
            _logger.LogWarning("siteRoot/homePage content type not found - skipping site content node seeding.");
            return;
        }

        int? siteRootTemplateId = (await _templateService.GetAsync(SiteRootTemplateAlias))?.Id;

        // A genuinely fresh install has no root at all - create the one siteRoot node, so the tree
        // is buildable from nothing without an editor having to place it by hand.
        IEnumerable<IContent> roots = _contentService.GetRootContent();
        if (!roots.Any())
        {
            IContent root = _contentService.Create("Varmelast", Constants.System.Root, SiteRootAlias);
            if (siteRootTemplateId.HasValue)
            {
                root.TemplateId = siteRootTemplateId;
            }

            _contentService.Save(root);
            await ContentTypeEnsure.PublishAsync(root, _contentPublishingService, _logger);
            _logger.LogInformation("Created the siteRoot content node.");
        }

        foreach (IContent root in _contentService.GetRootContent())
        {
            // The root node itself redirects to the home page (Views/siteRoot.cshtml), except when
            // the site's home page IS the root node - then there is nothing to redirect.
            bool rootIsHomePage = root.ContentType.Alias.Equals(HomePageAlias, StringComparison.OrdinalIgnoreCase);
            IContent? homePage = rootIsHomePage
                ? root
                : await EnsureNamedHomePageAsync(root, homeTemplateId);

            if (homePage is null)
            {
                continue;
            }

            if (homeTemplateId.HasValue && homePage.TemplateId != homeTemplateId)
            {
                homePage.TemplateId = homeTemplateId;
                _contentService.Save(homePage);
                await ContentTypeEnsure.PublishAsync(homePage, _contentPublishingService, _logger);
            }

            await EnsureComponentsFolderForNodeAsync(homePage);

            // The custom 404 page (VU-3). Sits under homePage so NotFoundPageContentFinder finds it
            // by walking homePage's children.
            await EnsureNotFoundPageNodeAsync(homePage, notFoundTemplateId);

            // The site-wide component folder: a SIBLING of homePage under siteRoot, not inside it.
            await EnsureGlobalComponentsFolderAsync(root);
        }
    }

    private async Task<IContent?> EnsureNamedHomePageAsync(IContent root, int? homeTemplateId)
    {
        List<IContent> siblings = GetChildren(root);

        IContent? existing = siblings.FirstOrDefault(c =>
            c.ContentType.Alias.Equals(HomePageAlias, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            return existing;
        }

        // Named "Home" - the display name is editorial; the alias is what this code matches on.
        return await ContentTypeEnsure.EnsureNamedChildAsync(
            _contentService, _contentPublishingService, _logger,
            siblings, root, HomePageAlias, "Home", homeTemplateId);
    }

    private async Task EnsureGlobalComponentsFolderAsync(IContent root)
    {
        List<IContent> siblings = GetChildren(root);

        bool exists = siblings.Any(c =>
            c.ContentType.Alias.Equals(GlobalComponentsFolderAlias, StringComparison.OrdinalIgnoreCase));

        if (exists)
        {
            return;
        }

        await ContentTypeEnsure.EnsureNamedChildAsync(
            _contentService, _contentPublishingService, _logger,
            siblings, root, GlobalComponentsFolderAlias, "Global Components", templateId: null);
    }

    // Every EXISTING page-like node gets its local Components folder on boot, not just pages
    // published from now on (those are PageComponentsFolderCreator's job). Without this pass a page
    // that already existed when this code first shipped would sit folder-less until it happened to
    // be re-published.
    private async Task EnsureComponentsFolderForNodeAsync(IContent page)
    {
        List<IContent> children = GetChildren(page);

        bool exists = children.Any(c =>
            c.ContentType.Alias.Equals(PageComponentsFolderAlias, StringComparison.OrdinalIgnoreCase));

        if (exists)
        {
            return;
        }

        await ContentTypeEnsure.EnsureNamedChildAsync(
            _contentService, _contentPublishingService, _logger,
            children, page, PageComponentsFolderAlias, "Components", templateId: null);
    }

    // ---------------------------------------------------------------------------------------------
    // Custom 404 page (VU-3)
    // ---------------------------------------------------------------------------------------------

    // The article page type (VU-42). The Sitecore item it replaces is
    // /sitecore/content/Varmelast/Forside/Lastfordeling/Hvad er lastfordeling, i.e. an article sits
    // one level below a section page - which is why it is allowed under homePage (this project's
    // generic page type, so sections live under Home).
    //
    // Two component regions rather than homePage's one flat list, because "which column does this
    // component belong to" is not expressible in a single picked list: mainComponents is the centre
    // column below the body, sidebarComponents the right column below the share links. Each reads
    // its own picker data type, so each region's filter lists only what belongs there.
    //
    // Deliberately NO globalComponents: the live article page has no equivalent of a site-wide
    // component list.
    private async Task<int?> EnsureArticlePageTypeAsync(Guid userKey)
    {
        IContentType? articleType = _contentTypeService.Get(ArticlePageAlias);
        bool created = false;

        if (articleType is null)
        {
            IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
                _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
            IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
                _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
            IDataType? richText = await ContentTypeEnsure.ResolveDataTypeAsync(
                _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Rich Text Editor", "Umbraco.RichText");
            IDataType? articleMainPicker = await _dataTypeService.GetAsync(ArticleMainPickerName);
            IDataType? articleSidebarPicker = await _dataTypeService.GetAsync(ArticleSidebarPickerName);

            // The shipped Media Picker already restricts the editor to a single selection
            // (multiple=False, validationLimit max=1), which is all "single" needs. It does NOT
            // restrict the media type, so an editor could pick a PDF: an image-only filter would
            // need a dedicated data type of this project's own, and none is needed until someone
            // actually mis-picks.
            // shortcut: single image selection relies on the shipped Media Picker's defaults rather
            // than a dedicated data type; create one when a media-type filter is required.
            IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
                _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");

            if (textstring is null || textarea is null || richText is null || mediaPicker is null || articleMainPicker is null || articleSidebarPicker is null)
            {
                _logger.LogWarning(
                    "Could not resolve the article page's data types (Textstring/Textarea/Rich Text/pickers) - skipping {Alias}.",
                    ArticlePageAlias);
                return null;
            }

            var articleGroup = new PropertyGroup(isPublishing: false) { Name = "Article", Alias = "article" };
            articleGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading" });
            articleGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textarea, "intro") { Name = "Intro" });
            articleGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, richText, "body") { Name = "Body" });
            articleGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, mediaPicker!, "headerImage") { Name = "Header Image" });

            var componentsGroup = new PropertyGroup(isPublishing: false)
            {
                Name = "Components",
                Alias = "components",
                Type = PropertyGroupType.Tab,
            };
            componentsGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, articleMainPicker, "mainComponents") { Name = "Main Components" });
            componentsGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, articleSidebarPicker, "sidebarComponents") { Name = "Sidebar Components" });

            articleType = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = ArticlePageAlias,
                    Name = "Article Page (Varmelast)",
                    Icon = "icon-newspaper",
                    AllowedAsRoot = false,
                    PropertyGroups = new PropertyGroupCollection(new[] { articleGroup, componentsGroup }),
                },
                userKey);

            if (articleType is null)
            {
                return null;
            }

            created = true;
            _logger.LogInformation("Created the {Alias} content type.", ArticlePageAlias);
        }

        int? articleTemplateId = _environment.ThemeExists(ThemeFolder)
            ? await ContentTypeEnsure.EnsureTemplateAsync(
                _contentTypeService, _templateService, _logger, articleType,
                $"Article Page ({ThemeFolder})", ArticleTemplateAlias, userKey)
            : null;

        // With exactly one theme shipped, its template is what a NEW article defaults to. Same rule
        // and same caveat as homePage: only ever replaces the bare "{alias}" stub an editor has not
        // chosen against, never an editor's own default. Without it a newly created article keeps
        // Umbraco's per-alias stub template, which has no view and renders nothing.
        // Re-heal the property set on every boot (doc section 7). Without this, a property
        // added to the recipe after an install already created the type is missing forever - which
        // is exactly what happened to headerImage on the author's machine, where the type predates
        // it.
        await EnsureArticlePropertiesAsync(articleType, userKey);

        if (articleTemplateId.HasValue && ThemeExists(ThemeFolder))
        {
            IContentType freshArticle = _contentTypeService.Get(ArticlePageAlias) ?? articleType;
            bool defaultIsStub = freshArticle.DefaultTemplate is null
                || freshArticle.DefaultTemplate.Alias.Equals(ArticlePageAlias, StringComparison.OrdinalIgnoreCase);

            if (defaultIsStub)
            {
                ITemplate? articleTemplate = freshArticle.AllowedTemplates?.FirstOrDefault(t => t.Id == articleTemplateId.Value);
                if (articleTemplate is not null)
                {
                    freshArticle.SetDefaultTemplate(articleTemplate);
                    Attempt<ContentTypeOperationStatus> defaultAttempt = await _contentTypeService.UpdateAsync(freshArticle, userKey);
                    if (!defaultAttempt.Success)
                    {
                        _logger.LogWarning(
                            "Failed to set {Template} as {Alias}'s default template: {Status}",
                            ArticleTemplateAlias, ArticlePageAlias, defaultAttempt.Result);
                    }
                }
            }
        }

        // homePage -> article. Uses the freshly resolved copy the same way
        // EnsureHomePageTypeAsync does, so a homePage in-memory object that predates this boot's own
        // writes is not the one saved.
        IContentType? parentType = _contentTypeService.Get("homePage");
        if (parentType is not null)
        {
            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
                _contentTypeService, _logger, parentType, ArticlePageAlias, userKey);
        }

        // article -> its own local Components folder (what PageComponentsFolderCreator then makes).
        await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
            _contentTypeService, _logger, articleType, PageComponentsFolderAlias, userKey);

        if (created)
        {
            _logger.LogInformation("Article page type ensured with the {Template} template.", ArticleTemplateAlias);
        }

        return articleTemplateId;
    }

    // Ensures the article's Article-tab properties exist, self-healing (doc section 7).
    // Each call is a no-op once the property is there, so this runs on every boot.
    private async Task EnsureArticlePropertiesAsync(IContentType articleType, Guid userKey)
    {
        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? richText = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Rich Text Editor", "Umbraco.RichText");

        // Same shipped picker as the creation path above; see the shortcut note there.
        IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");
        IDataType? articleMainPicker = await _dataTypeService.GetAsync(ArticleMainPickerName);
        IDataType? articleSidebarPicker = await _dataTypeService.GetAsync(ArticleSidebarPickerName);

        (string Alias, string Name, IDataType? Type)[] articleProperties =
        {
            ("heading", "Heading", textstring),
            ("intro", "Intro", textarea),
            ("body", "Body", richText),
            ("headerImage", "Header Image", mediaPicker),
        };

        // The group is re-resolved inside each call, because an earlier save in this same loop
        // replaces the in-memory copy (the same stale-snapshot guard the meta pass documents).
        foreach ((string alias, string name, IDataType? type) in articleProperties)
        {
            await ContentTypeEnsure.EnsureContentTypePropertyAsync(
                _contentTypeService, _shortStringHelper, _logger, articleType,
                "article", alias, name, type, userKey,
                groupName: "Article", createGroupIfMissing: true);
        }

        await ContentTypeEnsure.EnsureContentTypePropertyAsync(
            _contentTypeService, _shortStringHelper, _logger, articleType,
            "components", "mainComponents", "Main Components", articleMainPicker, userKey,
            groupName: "Components", createGroupIfMissing: true);

        await ContentTypeEnsure.EnsureContentTypePropertyAsync(
            _contentTypeService, _shortStringHelper, _logger, articleType,
            "components", "sidebarComponents", "Sidebar Components", articleSidebarPicker, userKey,
            groupName: "Components", createGroupIfMissing: true);
    }

    // ---------------------------------------------------------------------------------------------
    // Callout (VU-47)
    // ---------------------------------------------------------------------------------------------

    // The article page's callout: the coloured box in the right column, with an optional picture
    // above it. Four of them stack there on the live page, in all three colour variants, so the
    // colour is a dropdown rather than three near-identical types (the same decision
    // EnsureSplitMediaBoxComponentTypeAsync documents for its background).
    //
    // Registered into the SIDEBAR picker only, and deliberately absent from ComponentAliases: the
    // callout only ever belongs in the article's right column, and the loop above makes whatever it
    // lists pickable in the generic Page/Global pickers too - which would put a callout on the home
    // page's Components tab, where the live site has none.
    private async Task<IContentType?> EnsureCalloutComponentTypeAsync(Guid userKey)
    {
        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? richText = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Rich Text Editor", "Umbraco.RichText");

        if (textstring is null || richText is null)
        {
            _logger.LogWarning("Could not resolve the Textstring/Rich Text data types - skipping the callout component.");
            return null;
        }

        // The source's three colour variants, as the class suffixes the compiled CSS selects on:
        // article__callout--{variant} and article__callout--{variant}--varmelast_dk, where
        // --varmelast_dk is the Sitecore site name the stylesheet was built under.
        IDataType? variantType = await ContentTypeEnsure.EnsureValueListDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, _logger,
            "Callout Variant", "Umbraco.DropDown.Flexible",
            ["primary", "secondary", "tertiary"], multiple: false, userKey);

        if (variantType is null)
        {
            _logger.LogWarning("Could not resolve the Callout Variant data type - skipping the callout component.");
            return null;
        }

        IContentType? existing = _contentTypeService.Get("varmelastCalloutComponent");
        if (existing is null)
        {
            // The shipped Media Picker already restricts the editor to a single selection; see the
            // same shortcut note on the article page's headerImage.
            IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
                _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");

            var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, variantType, "variant") { Name = "Variant" });
            if (mediaPicker is not null)
            {
                propertyGroup.PropertyTypes!.Add(
                    new PropertyType(_shortStringHelper, mediaPicker, "image") { Name = "Image (optional)" });
            }
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading" });
            // Rich text, and rendered UNWRAPPED: on the live page callouts 1 and 4 have no <p> around
            // their text and callouts 2 and 3 do, which is exactly what the editor typed. A
            // textarea here would flatten that into one line, and a wrapper in the partial would
            // invent a <p> the source does not have.
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, richText, "text") { Name = "Text" });

            existing = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = "varmelastCalloutComponent",
                    Name = "Callout (Varmelast)",
                    // An icon this project already ships on another type, rather than a name taken on
                    // trust: an unrecognised one falls back to Umbraco's generic document glyph.
                    Icon = "icon-document",
                    AllowedAsRoot = false,
                    PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
                },
                userKey);

            if (existing is null)
            {
                return null;
            }

            _logger.LogInformation("Created the varmelastCalloutComponent content type.");
        }

        // Creatable in both component folders, pickable in the sidebar picker. Outside the create
        // block for the reason EnsureSplitBoxComponentTypeAsync documents: an install whose type
        // already exists must still be made pickable, or a component that lost its way into the
        // picker filter can never be picked again.
        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, "varmelastCalloutComponent", PageComponentsFolderAlias, userKey);
        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, "varmelastCalloutComponent", GlobalComponentsFolderAlias, userKey);
        await EnsureComponentPickableInAsync(existing, ArticleSidebarPickerName, userKey);

        return existing;
    }

    // ---------------------------------------------------------------------------------------------
    // Fact Box (VU-48)
    // ---------------------------------------------------------------------------------------------

    // The article page's fact box: a small label, a heading and a short paragraph, below the body in
    // the centre column.
    //
    // Its own type rather than a reuse of varmelastFactBoxComponent: that one is VU-30's CHILD of the
    // split box - a heading, a sub-heading and a link list, sized by a column-width dropdown and
    // rendered inside the split box's grey band. This is a different design on a different parent,
    // and forcing the two into one type would put two markup shapes and four irrelevant properties
    // on whichever of them an editor opened. Registered into the MAIN picker only, for the
    // mirror-image reason the callout is in the sidebar one.
    private async Task<IContentType?> EnsureArticleFactBoxComponentTypeAsync(Guid userKey)
    {
        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? richText = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Rich Text Editor", "Umbraco.RichText");

        if (textstring is null || richText is null)
        {
            _logger.LogWarning("Could not resolve the Textstring/Rich Text data types - skipping the article fact box component.");
            return null;
        }

        IContentType? existing = _contentTypeService.Get("varmelastArticleFactBoxComponent");
        if (existing is null)
        {
            var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textstring, "label") { Name = "Label" });
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading" });
            // Rich text, and output unchanged: the sample is one <p> carrying <strong> and a trailing
            // &nbsp;. Same reasoning as the callout's text - adding or stripping here would change
            // what the editor typed.
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, richText, "text") { Name = "Text" });

            existing = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = "varmelastArticleFactBoxComponent",
                    Name = "Fact Box (Varmelast)",
                    Icon = "icon-document",
                    AllowedAsRoot = false,
                    PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
                },
                userKey);

            if (existing is null)
            {
                return null;
            }

            _logger.LogInformation("Created the varmelastArticleFactBoxComponent content type.");
        }

        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, "varmelastArticleFactBoxComponent", PageComponentsFolderAlias, userKey);
        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, "varmelastArticleFactBoxComponent", GlobalComponentsFolderAlias, userKey);
        await EnsureComponentPickableInAsync(existing, ArticleMainPickerName, userKey);

        return existing;
    }

    // ---------------------------------------------------------------------------------------------
    // Text Block (VU-49)
    // ---------------------------------------------------------------------------------------------

    // The article page's text block: the second, empty article__body the reference page carries
    // between the body and the fact box, made into a component so an editor can insert further text
    // in the same wrapper and styling as the main body, before or after other components.
    //
    // One rich-text field and nothing else. Also a main-picker component, so it does not reach the
    // sidebar picker (mirror of the fact box's reasoning).
    private async Task<IContentType?> EnsureTextBlockComponentTypeAsync(Guid userKey)
    {
        IDataType? richText = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Rich Text Editor", "Umbraco.RichText");

        if (richText is null)
        {
            _logger.LogWarning("Could not resolve the Rich Text data type - skipping the text block component.");
            return null;
        }

        IContentType? existing = _contentTypeService.Get("varmelastTextBlockComponent");
        if (existing is null)
        {
            var propertyGroup = new PropertyGroup(isPublishing: false) { Name = "Content", Alias = "content" };
            // Output unchanged, same as the callout's and the fact box's text: the wrapper is
            // _VarmelastTextBlock's, the inside is whatever the editor typed.
            propertyGroup.PropertyTypes!.Add(
                new PropertyType(_shortStringHelper, richText, "text") { Name = "Text" });

            existing = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = "varmelastTextBlockComponent",
                    Name = "Text Block (Varmelast)",
                    Icon = "icon-document",
                    AllowedAsRoot = false,
                    PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup }),
                },
                userKey);

            if (existing is null)
            {
                return null;
            }

            _logger.LogInformation("Created the varmelastTextBlockComponent content type.");
        }

        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, "varmelastTextBlockComponent", PageComponentsFolderAlias, userKey);
        await EnsureChildTypeAllowedAsync(_contentTypeService, _logger, null, "varmelastTextBlockComponent", GlobalComponentsFolderAlias, userKey);
        await EnsureComponentPickableInAsync(existing, ArticleMainPickerName, userKey);

        return existing;
    }

    // The notFoundPage type, its template, and the allow-list entry on homePage. Type and node are
    // theme-agnostic; the template is gated on the theme folder actually shipping a 404 view, so a
    // deployment without one does not advertise a template with no file behind it.

    // The sectionPage type, its template, and the allow-list entries on homePage and at root. It
    // carries no properties at all - the live site's section pages hold nothing but children, which
    // is the whole point of the type: an organisational node that still gets a URL.
    private async Task<int?> EnsureSectionPageTypeAsync(Guid userKey)
    {
        IContentType? sectionType = _contentTypeService.Get(SectionPageAlias);
        if (sectionType is null)
        {
            sectionType = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = SectionPageAlias,
                    Name = "Section Page",
                    Icon = "icon-umbrella",
                    AllowedAsRoot = true,
                },
                userKey);

            if (sectionType is null)
            {
                return null;
            }

            _logger.LogInformation("Created the sectionPage content type.");
        }

        // Sections may hang off the home page or sit at the root, so both gates are opened.
        foreach (IContentType? parent in new[] { _contentTypeService.Get(HomePageAlias), _contentTypeService.Get(SiteRootAlias) })
        {
            if (parent is null)
            {
                continue;
            }

            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
                _contentTypeService, _logger, parent, SectionPageAlias, userKey);
        }

        int? sectionTemplateId = _environment.ThemeExists(ThemeFolder)
            ? await ContentTypeEnsure.EnsureTemplateAsync(
                _contentTypeService, _templateService, _logger, sectionType,
                $"Section Page ({ThemeFolder})", SectionTemplateAlias, userKey)
            : null;

        // Allowing the template is not enough: EnsureTemplateAsync only adds it to AllowedTemplates,
        // and Umbraco leaves a new node's template null unless the TYPE has a default. A section page
        // created without one resolves to a 404 rather than a redirect - which is what happened to the
        // first node. Same SetDefaultTemplate step homePage and varmelastArticlePage already do.
        if (sectionTemplateId.HasValue && ThemeExists(ThemeFolder))
        {
            IContentType freshSection = _contentTypeService.Get(SectionPageAlias) ?? sectionType;
            bool defaultIsStub = freshSection.DefaultTemplate is null
                || freshSection.DefaultTemplate.Alias.Equals(SectionPageAlias, StringComparison.OrdinalIgnoreCase);

            if (defaultIsStub)
            {
                ITemplate? sectionTemplate = freshSection.AllowedTemplates?.FirstOrDefault(t => t.Id == sectionTemplateId.Value);
                if (sectionTemplate is not null)
                {
                    freshSection.SetDefaultTemplate(sectionTemplate);
                    Attempt<ContentTypeOperationStatus> defaultAttempt = await _contentTypeService.UpdateAsync(freshSection, userKey);
                    if (!defaultAttempt.Success)
                    {
                        _logger.LogWarning(
                            "Failed to set {Template} as {Alias}'s default template: {Status}",
                            SectionTemplateAlias, SectionPageAlias, defaultAttempt.Result);
                    }
                }
            }
        }

        return sectionTemplateId;
    }

    // ---------------------------------------------------------------------------------------------
    // Navigation tab
    // ---------------------------------------------------------------------------------------------

    // The two page types a navigation is built from. homePage is deliberately absent: it is the site
    // itself, the thing a navigation sits ON, not an entry in one.
    private static readonly string[] NavigationTabAliases = { SectionPageAlias, ArticlePageAlias };

    // A "Navigation" tab on each of them: two toggles for the navigation the page appears in, and the
    // title the navigation shows. Until this tab existed there was no way to keep a page out of a
    // navigation, and no way to call it something other than its page name.
    //
    // Both toggles DEFAULT TO TRUE. A new property on an existing type reads as false on a node that
    // predates it, so defaulting to false would empty every navigation on the next boot - which is
    // exactly what the value pass below exists to prevent. Opt-out, not opt-in.
    //
    // The group is created here rather than by EnsureContentTypePropertyAsync because that helper makes
    // a plain group and the user asked for a TAB - a tab is what puts the editor on its own page
    // instead of a section under an existing one. The Components tab is created the same way.
    private async Task EnsureNavigationTabsAsync(Guid userKey)
    {
        IDataType? trueFalse = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Truefalse", "Umbraco.TrueFalse");
        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");

        if (trueFalse is null || textstring is null)
        {
            _logger.LogWarning("Could not resolve the Truefalse/Textstring data types - skipping the navigation tab.");
            return;
        }

        const string groupAlias = "navigation";

        (string Alias, string Name, IDataType? Type)[] navigationProperties =
        {
            ("showInMainNav", "Show in main navigation", trueFalse),
            ("showInSecondaryNav", "Show in secondary navigation", trueFalse),
            ("navTitle", "Title in navigation", textstring),
        };

        foreach (string typeAlias in NavigationTabAliases)
        {
            IContentType? contentType = _contentTypeService.Get(typeAlias);
            if (contentType is null)
            {
                continue;
            }

            // Get-or-create the tab, and heal one a previous boot made as a plain group.
            PropertyGroup? group = contentType.PropertyGroups.FirstOrDefault(g => g.Alias == groupAlias);
            if (group is null || group.Type != PropertyGroupType.Tab)
            {
                if (group is null)
                {
                    var groups = contentType.PropertyGroups.ToList();
                    groups.Add(new PropertyGroup(isPublishing: false)
                    {
                        Name = "Navigation",
                        Alias = groupAlias,
                        Type = PropertyGroupType.Tab,
                    });
                    contentType.PropertyGroups = new PropertyGroupCollection(groups);
                }
                else
                {
                    group.Type = PropertyGroupType.Tab;
                }

                Attempt<ContentTypeOperationStatus> groupAttempt = await _contentTypeService.UpdateAsync(contentType, userKey);
                if (!groupAttempt.Success)
                {
                    _logger.LogWarning(
                        "Failed to add the Navigation tab to {Alias}: {Status}",
                        typeAlias,
                        groupAttempt.Result);
                    continue;
                }

                // Re-read: the save above replaced the in-memory copy, and the property loop below
                // finds the group on the object it is handed.
                contentType = _contentTypeService.Get(typeAlias) ?? contentType;
            }

            foreach ((string alias, string name, IDataType? dataType) in navigationProperties)
            {
                await ContentTypeEnsure.EnsureContentTypePropertyAsync(
                    _contentTypeService, _shortStringHelper, _logger, contentType,
                    groupAlias, alias, name, dataType, userKey);
            }
        }
    }

    // Heals the navigation values on the nodes that predate the tab. A toggle that has never been set
    // reads as false, which would drop those pages out of every navigation - the opposite of what an
    // existing site needs. So an absent value is written as true, once.
    //
    // Guarded on the VALUE, not on HasProperty: HasProperty asks whether the content type defines the
    // property, which is true for every node of these two types the moment the tab exists - so a guard
    // built on it heals nothing and looks like it worked. A node an editor has already switched OFF
    // has a value (false) and is left alone; only a node with no value at all gets the default.
    private async Task EnsureNavigationValuesAsync(Guid userKey)
    {
        int healed = 0;

        foreach (string typeAlias in NavigationTabAliases)
        {
            IContentType? contentType = _contentTypeService.Get(typeAlias);
            if (contentType is null)
            {
                continue;
            }

            foreach (IContent node in _contentService.GetPagedOfType(contentType.Id, 0, 500, out _, null!, null))
            {
                // GetPagedOfType returns trashed nodes too, and publishing one fails with InTrash - which
                    // reads as a broken heal rather than a node that should never have been touched.
                if (node.Trashed)
                {
                    continue;
                }

                // Both page types in NavigationTabAliases are culture-variant, so a write has to name
                // the culture it is for: SetValue(alias, value) with a null culture throws
                // "Variation <null>,<null> is not supported by the property type", and that exception
                // took the whole application start down with it. The publish walk below already
                // resolved this same choice; it is hoisted here so the read and the write agree.
                string culture = contentType.Variations == ContentVariation.Culture
                    ? "da"
                    : Constants.System.InvariantCulture;

                bool changed = false;

                if (node.GetValue("showInMainNav", culture) is null)
                {
                    node.SetValue("showInMainNav", true, culture);
                    changed = true;
                }

                if (node.GetValue("showInSecondaryNav", culture) is null)
                {
                    node.SetValue("showInSecondaryNav", true, culture);
                    changed = true;
                }

                if (!changed)
                {
                    continue;
                }

                // Published, not only saved: the navigation renders the published version, so a
                // draft-only write would not show up. Same culture walk the section-page template heal
                // uses - an empty culture list is a silent no-op that still reports Success.
                _contentService.Save(node);

                var cultures = new List<CulturePublishScheduleModel>
                {
                    new()
                    {
                        Culture = culture,
                    },
                };

                Attempt<ContentPublishingResult, ContentPublishingOperationStatus> publishAttempt =
                    await _contentPublishingService.PublishAsync(node.Key, cultures, userKey);

                if (!publishAttempt.Success)
                {
                    _logger.LogWarning(
                        "Failed to publish {Name} while healing its navigation values: {Status}",
                        node.Name,
                        publishAttempt.Status);
                    continue;
                }

                healed++;
            }
        }

        if (healed > 0)
        {
            _logger.LogInformation(
                "Defaulted the navigation toggles on for {Healed} page(s) that predate the Navigation tab.",
                healed);
        }
    }

    // Heals the section pages that already exist. Setting the type's default template does not reach
    // back into a node created while the type had none: Umbraco stamps a node's templateId when it is
    // SAVED AND PUBLISHED, so every section page made before the default existed is stuck resolving
    // to the site's 404 page instead of redirecting to its first child. That is exactly what the
    // first node did.
    //
    // Publishing, not just saving: a save writes a draft, and the published version is the one the
    // content finder reads. PublishIfNeededAsync is the wrong helper here precisely because the node
    // is already published - it would save and skip the publish, which is a no-op that looks like a
    // heal. The guard is the node's own template, so an already-correct node is never touched and no
    // version churns on later boots.
    private async Task EnsureSectionPageNodeTemplatesAsync(Guid userKey)
    {
        IContentType? sectionType = _contentTypeService.Get(SectionPageAlias);
        if (sectionType?.DefaultTemplate is null)
        {
            return;
        }

        int healed = 0;
        foreach (IContent node in _contentService.GetPagedOfType(sectionType.Id, 0, 100, out _, null!, null))
        {
            // "Has no template at all", not "has a different one": the defect is a node created
            // before the type had a default, and comparing ids here is a trap - the type's
            // DefaultTemplate.Id and the node's stored TemplateId are drawn from different id spaces
            // (cmsTemplate.pk against cmsTemplate.nodeId), so an equality guard never matches and the
            // heal re-saves the same node on every boot forever. A node an editor deliberately gave a
            // different template is left alone either way.
            if (node.TemplateId is not null && node.TemplateId != 0)
            {
                continue;
            }

            // A save alone does not adopt the type's default for a node that already has none, so the template is
            // set here - the one thing the backoffice's own save does that a bare Save() does not.
            node.TemplateId = sectionType.DefaultTemplate.Id;

            _contentService.Save(node);

            // Publish, not just save: a save writes a draft, and the published version is the one the
            // content finder reads. The culture comes off the type's own variation - an empty culture
            // list is a silent no-op that still reports Success, which would leave this looking healed
            // while the published version kept its null template.
            var cultures = new List<CulturePublishScheduleModel>
            {
                new() { Culture = sectionType.Variations == ContentVariation.Culture ? "da" : Constants.System.InvariantCulture },
            };

            Attempt<ContentPublishingResult, ContentPublishingOperationStatus> publishAttempt =
                await _contentPublishingService.PublishAsync(node.Key, cultures, userKey);

            if (!publishAttempt.Success)
            {
                _logger.LogWarning(
                    "Failed to publish {Name} while healing its template: {Status}",
                    node.Name,
                    publishAttempt.Status);
                continue;
            }

            healed++;
        }

        if (healed > 0)
        {
            _logger.LogInformation(
                "Assigned the {Template} template to {Healed} existing section page(s), so they redirect instead of 404ing.",
                SectionTemplateAlias,
                healed);
        }
    }

    // The custom 404 page (VU-3). Runs after homePage exists: it needs the parent type to allow
    // notFoundPage as a child, and homePage is created in this same method. It also runs AFTER
    // EnsureArticlePageTypeAsync, because it reuses that type's template and its two pickers.
    //
    // VU-3 first shipped half-built: the finder, the type and the node landed, but the template was
    // a bare document (Layout = null) with two properties - a Textstring heading and a plain-text
    // bodyText that could not hold a link. The live site's 404
    // (https://www.varmelast.dk/lastfordeling/hvad-er-lastfordelingadasdf) is NOT a special page
    // shape: it renders through the ARTICLE page's own template - the same breadcrumb row, the same
    // large-3 / large-6 / large-3 grid, the same section navigation and Print/Email share links, and
    // a rich-text body holding a mailto link and a link home.
    //
    // So the 404 carries the article's content shape and renders through
    // Views/Themes/Varmelast/articlePageVarmelast.cshtml. No template of its own, no duplicated
    // markup, and every later improvement to the article page reaches the 404 for free.
    //
    // The type keeps its own alias because NotFoundPageContentFinder, CultureVariantAliases and the
    // noindex fallback all key on "notFoundPage" - here it means "this node is the 404", not "this
    // is a different kind of page".
    private async Task<int?> EnsureNotFoundPageTypeAsync(Guid userKey)
    {
        IContentType? notFoundType = _contentTypeService.Get(NotFoundPageAlias);

        if (notFoundType is null)
        {
            notFoundType = await ContentTypeEnsure.CreateContentTypeAsync(
                _contentTypeService,
                _logger,
                new ContentType(_shortStringHelper, -1)
                {
                    Alias = NotFoundPageAlias,
                    Name = "404 Page",
                    Icon = "icon-alert",
                    AllowedAsRoot = false,
                },
                userKey);

            if (notFoundType is null)
            {
                return null;
            }

            _logger.LogInformation("Created the notFoundPage content type.");
        }

        await EnsureNotFoundPropertiesAsync(userKey);

        // The article page's template, allowed here rather than one of our own - see the method's
        // comment. EnsureTemplateAsync finds the one EnsureArticlePageTypeAsync already created and
        // adds it to this type's allowed list, so it never makes a second template. On a fresh
        // install the 404 therefore has exactly the template it should: the article's.
        int? notFoundTemplateId = _environment.ThemeExists(ThemeFolder)
            ? await ContentTypeEnsure.EnsureTemplateAsync(
                _contentTypeService, _templateService, _logger, notFoundType,
                $"Article Page ({ThemeFolder})", ArticleTemplateAlias, userKey)
            : null;

        // A 404 lives under the home page, so homePage must allow it - without this the node cannot
        // be created at all and NotFoundPageContentFinder finds nothing.
        if (_contentTypeService.Get(HomePageAlias) is { } homePageType)
        {
            await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
                _contentTypeService, _logger, homePageType, NotFoundPageAlias, userKey);
        }

        return notFoundTemplateId;
    }

    // What this repo's own seed wrote into the 404 before VU-3 finished its theming. A field still
    // holding one of these has never been touched by a human, so this story replaces it with the
    // live site's copy. Anything else is an editor's and is left alone.
    private const string LegacyNotFoundHeading = "Page not found";
    private const string LegacyNotFoundBody = "Sorry, the page you were looking for could not be found.";
    private const string LegacyNotFoundNodeName = "404 Page";

    // The live site's 404 copy, taken from its article__body and title on
    // https://www.varmelast.dk/lastfordeling/hvad-er-lastfordelingadasdf. Emitted verbatim into the
    // article body: the entities are the live page's own, and re-encoding them would change bytes
    // an editor diffs against the reference.
    //
    // The node name matters too, and not only in the tree: _VarmelastLayout builds the <title> and
    // og:title from Model.Name, so the live site's "Varmelast - 404" comes from its node being named
    // "404" rather than "404 Page".
    private const string LiveNotFoundNodeName = "404";
    private const string LiveNotFoundHeading = "404";
    private const string LiveNotFoundIntro = "Siden blev ikke fundet";
    private const string LiveNotFoundBody =
        """"
        <p>Du kan sende en mail om dit problem til vagt@varmelast.dk eller v&aelig;lge at g&aring; til forsiden: <a href="/">Klik her</a>&nbsp;<br />
        <br />
        Med venlig hilsen&nbsp;<br />
        Varmelast</p>
        <p>&nbsp;</p>
        """";

    // The 404's content fields: exactly the article page's, so an editor can put the same content in
    // a 404 as in any article - a heading, an intro, a rich-text body, a header image, and
    // components in the main and sidebar regions.
    //
    // They land in the type's existing "content" group rather than a new "article" one, so an
    // editor opens the 404 and sees one Content tab holding all five - and so adding a field never
    // has to move "heading" out of the group it already sits in.
    private async Task EnsureNotFoundPropertiesAsync(Guid userKey)
    {
        IDataType? textstring = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textstring", "Umbraco.TextBox");
        IDataType? textarea = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Textarea", "Umbraco.TextArea");
        IDataType? richText = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Rich Text Editor", "Umbraco.RichText");

        // Same shipped picker as the article page's creation path; see the shortcut note there.
        IDataType? mediaPicker = await ContentTypeEnsure.ResolveDataTypeAsync(
            _dataTypeService, _propertyEditors, _configurationEditorJsonSerializer, "Media Picker", "Umbraco.MediaPicker3");

        // The article page's OWN two pickers, and the group alias it puts them in: a component an
        // editor can place in an article's sidebar can be placed in the 404's, rather than the 404
        // needing pickers of its own that would register the same components a second time.
        IDataType? articleMainPicker = await _dataTypeService.GetAsync(ArticleMainPickerName);
        IDataType? articleSidebarPicker = await _dataTypeService.GetAsync(ArticleSidebarPickerName);

        (string Alias, string Name, IDataType? Type)[] properties =
        {
            ("heading", "Heading", textstring),
            ("intro", "Intro", textarea),
            ("body", "Body", richText),
            ("headerImage", "Header Image", mediaPicker),
        };

        // Re-resolved inside each call: the helper saves the type each time, so a copy held from
        // the previous iteration predates that save.
        foreach ((string alias, string name, IDataType? type) in properties)
        {
            IContentType? fresh = _contentTypeService.Get(NotFoundPageAlias);
            if (fresh is null)
            {
                return;
            }

            await ContentTypeEnsure.EnsureContentTypePropertyAsync(
                _contentTypeService, _shortStringHelper, _logger, fresh,
                "content", alias, name, type, userKey,
                groupName: "Content", createGroupIfMissing: true);
        }

        IContentType? withContent = _contentTypeService.Get(NotFoundPageAlias);
        if (withContent is null)
        {
            return;
        }

        await ContentTypeEnsure.EnsureContentTypePropertyAsync(
            _contentTypeService, _shortStringHelper, _logger, withContent,
            "components", "mainComponents", "Main Components", articleMainPicker, userKey,
            groupName: "Components", createGroupIfMissing: true);

        await ContentTypeEnsure.EnsureContentTypePropertyAsync(
            _contentTypeService, _shortStringHelper, _logger, withContent,
            "components", "sidebarComponents", "Sidebar Components", articleSidebarPicker, userKey,
            groupName: "Components", createGroupIfMissing: true);
    }

    // Takes the 404's old plain-text bodyText field off the type, now that the article-shaped
    // rich-text body replaces it. Runs AFTER the nodes on purpose: SeedAndPublishAsync has to be
    // able to read whatever an editor wrote into bodyText on the one boot where the type and the
    // node are healed together, and a property removed from its type is unreadable on its node.
    //
    // Idempotent: once the field is gone this is a no-op.
    private async Task RemoveLegacyNotFoundBodyTextAsync(Guid userKey)
    {
        IContentType? notFoundType = _contentTypeService.Get(NotFoundPageAlias);
        if (notFoundType is null || notFoundType.PropertyTypes.All(p => p.Alias != "bodyText"))
        {
            return;
        }

        notFoundType.RemovePropertyType("bodyText");
        Attempt<ContentTypeOperationStatus> attempt = await _contentTypeService.UpdateAsync(notFoundType, userKey);
        if (!attempt.Success)
        {
            _logger.LogWarning("Failed to remove bodyText from {Alias}: {Status}", NotFoundPageAlias, attempt.Result);
            return;
        }

        _logger.LogInformation("Removed the 404's plain-text bodyText field, replaced by the rich-text body.");
    }

    // The 404 content node itself, under the home page. Created by code so a fresh clone has the
    // page; an editor then edits heading, intro, body and the two component regions in the
    // backoffice like any other node.
    private async Task EnsureNotFoundPageNodeAsync(IContent homePage, int? notFoundTemplateId)
    {
        List<IContent> children = GetChildren(homePage);

        if (children.FirstOrDefault(c => c.ContentType.Alias.Equals(NotFoundPageAlias, StringComparison.OrdinalIgnoreCase)) is { } existing)
        {
            // Heal, not only re-publish: a node the earlier version created carries that version's
            // copy and is stamped with its bare template, and both are wrong now.
            await SeedAndPublishAsync(existing, notFoundTemplateId);
            return;
        }

        IContent node = _contentService.Create(LiveNotFoundNodeName, homePage, NotFoundPageAlias);
        if (notFoundTemplateId.HasValue)
        {
            node.TemplateId = notFoundTemplateId;
        }

        children.Add(node);
        await SeedAndPublishAsync(node, notFoundTemplateId);
    }

    // Brings one 404 node up to VU-3: the live site's copy where a field is empty or still holds
    // this code's own older literal, the article template where the node is still stamped with the
    // bare one, and a value carried out of the old plain-text bodyText where an editor wrote one.
    //
    // An existing-but-unpublished node is re-published too: an earlier boot can save a node and
    // have the publish fail, which leaves it invisible to NotFoundPageContentFinder (the published
    // cache only holds published content) with no code path left to fix it.
    private async Task SeedAndPublishAsync(IContent node, int? notFoundTemplateId)
    {
        IContent fresh = _contentService.GetById(node.Id) ?? node;
        bool changed = false;

        // da, explicitly. notFoundPage is in CultureVariantAliases, so every property on it is
        // culture-variant and a SetValue without a culture throws "Variation <null,<null> is not
        // supported by the property type" - the same trap the heat data dictionary's seed documents.
        // The live site serves Danish, and an English 404 message is a separate content task.
        const string culture = "da";

        // bodyText is about to come off the type (RemoveLegacyNotFoundBodyTextAsync runs after the
        // nodes). Its one value from the earlier version is LegacyNotFoundBody, which the live copy
        // replaces; anything else was written by a human and moves across instead of being dropped.
        // HTML-encoded because it is plain text going into a rich-text field.
        string? legacyBody = fresh.GetValue<string>("bodyText", culture);
        if (!string.IsNullOrWhiteSpace(legacyBody) && legacyBody != LegacyNotFoundBody)
        {
            fresh.SetValue("body", "<p>" + System.Net.WebUtility.HtmlEncode(legacyBody) + "</p>", culture);
            changed = true;
        }

        string? heading = fresh.GetValue<string>("heading", culture);
        if (string.IsNullOrWhiteSpace(heading) || heading == LegacyNotFoundHeading)
        {
            fresh.SetValue("heading", LiveNotFoundHeading, culture);
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(fresh.GetValue<string>("intro", culture)))
        {
            fresh.SetValue("intro", LiveNotFoundIntro, culture);
            changed = true;
        }

        if (string.IsNullOrWhiteSpace(fresh.GetValue<string>("body", culture)))
        {
            fresh.SetValue("body", LiveNotFoundBody, culture);
            changed = true;
        }

        // The node's name. A culture-variant node's display name is a culture name too, and Umbraco
        // sanitises the invariant one away - without this the save fails with "Cannot save content
        // with an empty name", the one error message in this project that says nothing about
        // cultures. It is only ever set when the culture's name is missing, or still reads as the
        // legacy literal, so an editor's rename of the node survives every later boot.
        string? cultureName = fresh.GetCultureName(culture);
        if (string.IsNullOrWhiteSpace(cultureName) || cultureName == LegacyNotFoundNodeName)
        {
            fresh.SetCultureName(LiveNotFoundNodeName, culture);
            changed = true;
        }

        if (notFoundTemplateId.HasValue && fresh.TemplateId != notFoundTemplateId)
        {
            fresh.TemplateId = notFoundTemplateId;
            changed = true;
        }

        // Nothing to write and already published: the steady state, so every later boot is a no-op
        // here rather than a re-publish that churns the node's timestamp.
        if (!changed && fresh.Published)
        {
            return;
        }

        if (changed)
        {
            _contentService.Save(fresh);
        }

        // Published per culture, not with the invariant default: a culture-variant node published
        // with "*" publishes zero cultures and still reports Success, which would leave a 404 that
        // only exists as a draft and is invisible to NotFoundPageContentFinder.
        var cultures = new List<CulturePublishScheduleModel> { new() { Culture = culture } };
        Attempt<ContentPublishingResult, ContentPublishingOperationStatus> publishAttempt =
            await _contentPublishingService.PublishAsync(fresh.Key, cultures, Constants.Security.SuperUserKey);

        if (!publishAttempt.Success)
        {
            _logger.LogWarning("Failed to publish the notFoundPage content node {Key}: {Status}", fresh.Key, publishAttempt.Status);
            return;
        }

        _logger.LogInformation("Published the notFoundPage content node {Key}.", fresh.Key);
    }

    // Umbraco's content-tree paging API on IContent. loadTemplates: true, or TemplateId is never
    // populated and the template stamping above is a silent no-op.
    private List<IContent> GetChildren(IContent node) =>
        _contentService
            .GetPagedChildren(node.Id, 0, 100, out _, Array.Empty<string>(), null, null, true)
            .ToList();
}
