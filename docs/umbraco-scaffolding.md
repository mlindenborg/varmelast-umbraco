# Umbraco Scaffolding Standard

Use this file every time we add a document type/template/page/component in `varmelast-umbraco`.

The reference implementation is the working `umbraco-template` repo:

```text
C:\Users\m_lin\Documents\Repos\umbraco-template
```

Important reference files:

```text
umbraco-template/CLAUDE.md
umbraco-template/.claude/skills/umbraco-component/SKILL.md
umbraco-template/Routing/ThemeViewLocationExpander.cs
umbraco-template/EventHandlers/ContentTypeEnsure.cs
umbraco-template/EventHandlers/PageComponentsFolderCreator.cs
umbraco-template/EventHandlers/SiteRootTypeBootstrapper.cs
umbraco-template/EventHandlers/TemplateComposer.cs
umbraco-template/Ecommerce/EventHandlers/ShopContentTypeBootstrapper.cs
umbraco-template/Views/Themes/Corporate/homePageCorporate.cshtml
umbraco-template/Views/Themes/Corporate/corporateArticlePage.cshtml
umbraco-template/Views/Themes/Corporate/Components/_CorporateComponentRenderer.cshtml
umbraco-template/Views/Themes/Corporate/Components/_CorporateHero.cshtml
```

Current project:

```text
C:\Users\m_lin\Documents\Repos\varmelast-umbraco
```

This document is about structure only. Visual design, CSS, markup quality and styling are intentionally out of scope for now.

---

## 1. The core architecture

The site is built from these structural concepts:

1. There is one physical content root: `siteRoot`.
2. Under it there is one generic page type: `homePage`.
3. `homePage` is allowed as a child of itself so nested pages work without a separate nested-page type.
4. Every theme is a physical folder under `Views/Themes/<Theme>/`.
5. Everything that appears on a page is a real Umbraco content node.
6. Components are either local or global:
   - **Local components** live in a page-specific `pageComponentsFolder`, usually named `Components`.
   - **Global components** live in a site-wide `globalComponentsFolder`, usually named `Global Components`.
7. A page only renders components explicitly picked in its own Components tab.
8. A page template reads both component collections and sends them through one theme component renderer.

The component architecture in one sentence:

> Page content + local picked components + global picked components are rendered through one alias → partial map.

---

## 2. Required content tree structure

Basic target shape:

```text
siteRoot
├── homePage
│   ├── Components
│   │   └── <page-specific component nodes>
│   ├── themeSettings
│   └── nestedPage
│       └── Components
│           └── <nested page component nodes>
├── Global Components
│   └── <shared component nodes>
└── otherTopLevelPage
    └── Components
        └── <page-specific component nodes>
```

Notes:

- `Components` is the display name of the `pageComponentsFolder` content type.
- `Global Components` is the display name of the `globalComponentsFolder` content type.
- The reference repo's sample content places the site-wide `Global Components` folder as a sibling of `homePage` under `siteRoot`.
- Local vs global is **not two different component content-type systems**. It is where the component node lives and which picker it is selected through.

---

## 3. Standard alias and naming rules

Never invent a new shape if a standard alias already exists.

| Thing | Standard alias | Rule |
|---|---|---|
| Physical site root | `siteRoot` | One per site. `AllowedAsRoot = true`. |
| Generic page | `homePage` | Keep alias `homePage`, display name `Page`. |
| Local components folder | `pageComponentsFolder` | Display name `Components`. |
| Global components folder | `globalComponentsFolder` | Display name `Global Components`. |
| Page Components picker | `Page Components Picker` | Stores page-local selected components. |
| Global Components picker | `Global Components Picker` | Stores site-wide selected components. |
| Theme folder | `Views/Themes/<Theme>/` | Example: `Views/Themes/Varmelast/`. |
| Layout | `Views/Themes/<Theme>/_<Theme>Layout.cshtml` | One per theme. |
| Page template | `<pageAlias><Theme>` | Example: `homePageVarmelast`, `articlePageVarmelast`. |
| Component alias | `<theme><ComponentName>` | Example: `varmelastHeroComponent`. |
| Component partial | `Views/Themes/<Theme>/Components/_<Theme><Name>.cshtml` | Example: `_VarmelastHero.cshtml`. |
| Component renderer | `Views/Themes/<Theme>/Components/_<Theme>ComponentRenderer.cshtml` | One alias → partial map per theme. |

Do not put unsuffixed component/view names inside a theme folder.

Example of wrong naming:

```text
Views/Themes/Varmelast/heroComponent.cshtml
Views/Themes/Varmelast/Components/_Hero.cshtml
```

Example of correct naming:

```text
Views/Themes/Varmelast/homePageVarmelast.cshtml
Views/Themes/Varmelast/Components/_VarmelastHero.cshtml
```

---

## 4. Required physical view structure

Use this shape:

```text
Views/
├── Partials/
│   ├── blockgrid/
│   ├── blocklist/
│   └── singleblock/
├── siteRoot.cshtml
├── Themes/
│   └── Varmelast/
│       ├── _VarmelastLayout.cshtml
│       ├── homePageVarmelast.cshtml
│       ├── articlePageVarmelast.cshtml
│       ├── notFoundPageVarmelast.cshtml
│       └── Components/
│           ├── _VarmelastComponentRenderer.cshtml
│           ├── _VarmelastHero.cshtml
│           └── _VarmelastServices.cshtml
└── _ViewImports.cshtml
```

Rules:

- `Views/Partials/blockgrid/`, `Views/Partials/blocklist/` and `Views/Partials/singleblock/` are Umbraco-owned rendering paths. Do not theme them.
- `Views/Themes/<Theme>/` owns theme layouts, theme page templates and theme component partials.
- Top-level `Views/` is only for:
  - shared theme-agnostic fallback views
  - genuinely non-themed backoffice/admin views
  - Umbraco-owned partial rendering paths
- Every view inside a theme folder must be theme-suffixed.
- Prefer one component renderer per theme. Do not copy the same alias → partial map into every page template.

---

## 5. Razor view resolution must be wired first

Before creating themed page templates, copy and adapt:

```text
umbraco-template/Routing/ThemeViewLocationExpander.cs
```

The class discovers all folders under `Views/Themes/` at startup and prepends them to Razor's view search paths.

Copy it into:

```text
varmelast-umbraco/Routing/ThemeViewLocationExpander.cs
```

Then register it in `Program.cs` after `.AddWebsite()`:

```csharp
builder.Services.Configure<Microsoft.AspNetCore.Mvc.Razor.RazorViewEngineOptions>(options =>
{
    options.ViewLocationExpanders.Add(new Varmelast.Umbraco.Routing.ThemeViewLocationExpander(builder.Environment));
});
```

The order matters. Registering it after `.AddWebsite()` makes the theme paths prepend last, so theme templates win over top-level stubs.

Without this expander, these calls will not resolve correctly:

```csharp
Layout = "~/Views/Themes/Varmelast/_VarmelastLayout.cshtml";

await Html.PartialAsync("Components/_VarmelastComponentRenderer", components);
```

---

## 6. Copy the shared Ensure helpers

Copy the structural helpers from the reference repo:

```text
umbraco-template/EventHandlers/ContentTypeEnsure.cs
umbraco-template/EventHandlers/PageComponentsFolderCreator.cs
```

Copy them into:

```text
varmelast-umbraco/EventHandlers/ContentTypeEnsure.cs
varmelast-umbraco/EventHandlers/PageComponentsFolderCreator.cs
```

Update namespaces after copying.

The reference namespace uses:

```csharp
namespace UmbracoPoc.EventHandlers;
```

For this repo use the project's own namespace convention, for example:

```csharp
namespace Varmelast.Umbraco.EventHandlers;
```

Do not copy `ShopContentTypeBootstrapper.cs` wholesale. It contains ecommerce/module/theme-specific logic. Use it as the reference example, but build a smaller `SiteStructureBootstrapper` for this project.

---

## 7. Content type/template seeding must be idempotent

Every content type, folder allow-list, picker filter entry and template should be created through an `Ensure*` pattern.

Rules:

- Check for existing content type first.
- Never delete content types during normal scaffolding.
- Never create duplicates.
- Resolve data types by name first.
- Re-heal missing properties, templates and allowed children on every boot.
- Publish created nodes with the invariant culture when needed.
- Use `Constants.Security.SuperUserKey` for bootstrapper writes.

Do not do structural creation by hand in the backoffice unless the code-driven path is genuinely unavailable. Code-driven structure is reproducible from a fresh clone.

---

## 8. Building a new page document type + template

Follow this every time.

### Step 1: Choose the alias

Use a theme-scoped page alias:

```text
varmelastArticlePage
varmelastAboutPage
varmelastContactPage
```

Do not rename the generic page alias:

```text
homePage
```

`homePage` remains the generic page type.

### Step 2: Create/get the content type

Use this pattern:

```csharp
IContentType? pageType = _contentTypeService.Get("varmelastArticlePage");

if (pageType is null)
{
    var articleGroup = new PropertyGroup(isPublishing: false)
    {
        Name = "Article",
        Alias = "article"
    };

    articleGroup.PropertyTypes!.Add(
        new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading" });

    articleGroup.PropertyTypes!.Add(
        new PropertyType(_shortStringHelper, textarea, "bodyText") { Name = "Body Text" });

    var propertyGroups = new List<PropertyGroup> { articleGroup };

    var componentsGroup = new PropertyGroup(isPublishing: false)
    {
        Name = "Components",
        Alias = "components",
        Type = PropertyGroupType.Tab
    };

    componentsGroup.PropertyTypes!.Add(
        new PropertyType(_shortStringHelper, pageComponentsPicker, "components")
        {
            Name = "Page Components"
        });

    componentsGroup.PropertyTypes!.Add(
        new PropertyType(_shortStringHelper, globalComponentsPicker, "globalComponents")
        {
            Name = "Global Components"
        });

    propertyGroups.Add(componentsGroup);

    var newPageType = new ContentType(_shortStringHelper, -1)
    {
        Alias = "varmelastArticlePage",
        Name = "Article Page (Varmelast)",
        Icon = "icon-newspaper",
        AllowedAsRoot = false,
        PropertyGroups = new PropertyGroupCollection(propertyGroups)
    };

    pageType = await CreateContentTypeAsync(newPageType, userKey);
}
```

### Step 3: Ensure the template

Template alias must match the physical view name.

```csharp
await ContentTypeEnsure.EnsureTemplateAsync(
    _contentTypeService,
    _templateService,
    _logger,
    pageType,
    "Content Page (Varmelast)",
    "articlePageVarmelast",
    userKey);
```

Physical view:

```text
Views/Themes/Varmelast/articlePageVarmelast.cshtml
```

For the generic page type, `homePage`, use exactly one template per theme:

```csharp
await ContentTypeEnsure.EnsureTemplateAsync(
    _contentTypeService,
    _templateService,
    _logger,
    homePageType,
    "Content Page (Varmelast)",
    "homePageVarmelast",
    userKey);
```

Physical view:

```text
Views/Themes/Varmelast/homePageVarmelast.cshtml
```

### Step 4: Wire allowed children

The parent of the page type must allow the page type.

```csharp
await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
    _contentTypeService,
    _logger,
    parentType,
    "varmelastArticlePage",
    userKey);
```

The page type must allow its own local Components folder.

```csharp
await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
    _contentTypeService,
    _logger,
    pageType,
    "pageComponentsFolder",
    userKey);
```

If the generic page can be nested, keep this:

```csharp
await ContentTypeEnsure.EnsureChildTypeAllowedAsync(
    _contentTypeService,
    _logger,
    homePageType,
    "homePage",
    userKey);
```

### Step 5: Create the themed page view

Minimum structural shape:

```csharp
@inherits Umbraco.Cms.Web.Common.Views.UmbracoViewPage
@{
    Layout = "~/Views/Themes/Varmelast/_VarmelastLayout.cshtml";

    var pageComponents = Model.Value<IEnumerable<IPublishedContent>>("components")
        ?? Enumerable.Empty<IPublishedContent>();

    var globalComponents = Model.Value<IEnumerable<IPublishedContent>>("globalComponents")
        ?? Enumerable.Empty<IPublishedContent>();

    var components = pageComponents.Concat(globalComponents).ToList();
}

@await Html.PartialAsync("Components/_VarmelastComponentRenderer", components)
```

Everything else is design/markup and comes later.

---

## 9. Building a new component

Follow this every time.

### Step 1: Choose the alias

Use:

```text
<varmelast><ComponentName>
```

Examples:

```text
varmelastHeroComponent
varmelastServicesComponent
varmelastFaqAccordion
```

Do not use:

```text
heroComponent
servicesComponent
```

### Step 2: Create the component content type

Example shape:

```csharp
IContentType? componentType = _contentTypeService.Get("varmelastHeroComponent");

if (componentType is null)
{
    var propertyGroup = new PropertyGroup(isPublishing: false)
    {
        Name = "Hero",
        Alias = "hero"
    };

    propertyGroup.PropertyTypes!.Add(
        new PropertyType(_shortStringHelper, textstring, "heading") { Name = "Heading" });

    propertyGroup.PropertyTypes!.Add(
        new PropertyType(_shortStringHelper, textarea, "bodyText") { Name = "Body Text" });

    var newComponentType = new ContentType(_shortStringHelper, -1)
    {
        Alias = "varmelastHeroComponent",
        Name = "Hero (Varmelast)",
        Icon = "icon-picture",
        AllowedAsRoot = false,
        PropertyGroups = new PropertyGroupCollection(new[] { propertyGroup })
    };

    componentType = await CreateContentTypeAsync(newComponentType, userKey);
}
```

Only create properties an editor actually needs. Do not create an editable property for every visual detail.

### Step 3: Allow the component in the right folders

Local-only component:

```csharp
await EnsureChildTypeAllowedAsync(
    _contentTypeService,
    _logger,
    pageComponentsFolderType,
    "varmelastHeroComponent",
    userKey);
```

Site-wide component:

```csharp
await EnsureChildTypeAllowedAsync(
    _contentTypeService,
    _logger,
    globalComponentsFolderType,
    "varmelastHeroComponent",
    userKey);
```

The reference repo allows most components under both folders. Either is valid, but make the choice deliberately.

### Step 4: Make it pickable

Being allowed under a Components folder only makes the component **creatable**. It does not make it selectable in a page's Components tab.

The page/global picker data types carry their own `Filter` allow-list. Add the component's content type key to both:

```csharp
private async Task EnsureComponentPickableAsync(
    IContentType componentType,
    Guid userKey)
{
    foreach (string pickerName in new[] { "Page Components Picker", "Global Components Picker" })
    {
        IDataType? picker = await _dataTypeService.GetAsync(pickerName);

        if (picker?.ConfigurationObject is not MultiNodePickerConfiguration config)
        {
            _logger.LogWarning(
                "Could not resolve {PickerName} configuration - skipping component picker filter update for {Alias}.",
                pickerName,
                componentType.Alias);

            continue;
        }

        var filterIds = (config.Filter ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select(id => id.Trim())
            .ToList();

        string componentKey = componentType.Key.ToString();

        if (filterIds.Any(id => id.Equals(componentKey, StringComparison.OrdinalIgnoreCase)))
        {
            continue;
        }

        filterIds.Add(componentKey);
        config.Filter = string.Join(",", filterIds);

        IConfigurationEditor configurationEditor = picker.Editor!.GetConfigurationEditor();
        picker.ConfigurationData = configurationEditor.FromConfigurationObject(
            config,
            _configurationEditorJsonSerializer);

        Attempt<IDataType, DataTypeOperationStatus> updateAttempt =
            await _dataTypeService.UpdateAsync(picker, userKey);

        if (!updateAttempt.Success)
        {
            _logger.LogWarning(
                "Failed to add {Alias} to {PickerName} filter: {Status}",
                componentType.Alias,
                pickerName,
                updateAttempt.Result);
        }
    }
}
```

Call it after the component is created:

```csharp
await EnsureComponentPickableAsync(componentType, userKey);
```

### Step 5: Create the Razor partial

Create:

```text
Views/Themes/Varmelast/Components/_VarmelastHero.cshtml
```

The partial receives the component content node:

```csharp
@inherits Umbraco.Cms.Web.Common.Views.UmbracoViewPage<IPublishedContent>
```

Design/markup comes later.

### Step 6: Register in the component renderer map

The theme component renderer maps content-type alias → component partial.

```csharp
@inherits Umbraco.Cms.Web.Common.Views.UmbracoViewPage<IEnumerable<IPublishedContent>>

@{
    var partialMap = new Dictionary<string, string>
    {
        { "varmelastHeroComponent", "Components/_VarmelastHero" },
        { "varmelastServicesComponent", "Components/_VarmelastServices" },
    };
}

@foreach (var component in Model)
{
    if (partialMap.TryGetValue(component.ContentType.Alias, out var partialName))
    {
        @await Html.PartialAsync(partialName, component)
    }
}
```

If the map entry is missing, the component exists and can be picked, but it silently renders nothing.

---

## 10. Components tab must exist on every page-like type

Every page-like content type needs this tab.

Property group:

```text
Name: Components
Alias: components
Type: Tab
```

Properties:

```text
components      -> Page Components
globalComponents -> Global Components
```

Data types:

```text
Page Components Picker
Global Components Picker
```

Umbraco 18 uses the MultiNodeTreePicker editor alias:

```text
Umbraco.MultiNodeTreePicker
```

But the UI alias must be the current one:

```text
Umb.PropertyEditorUi.ContentPicker
```

Do not use the old v17 alias automatically by guessing. The reference repo explicitly heals this alias:

```text
umbraco-template/Ecommerce/EventHandlers/ShopContentTypeBootstrapper.cs
```

Look at:

```csharp
EnsureComponentPickerDataTypesAsync
```

The picker data types must exist before page content types are created, or the Components tab can be skipped silently.

---

## 11. Local components folder creation

Copy this behavior from the reference repo:

```text
umbraco-template/EventHandlers/PageComponentsFolderCreator.cs
```

The handler listens for `ContentPublishedNotification` and creates a `pageComponentsFolder` under every page-like node when it is first published.

The page-like alias list must be maintained.

Current reference list includes:

```text
memberPage
shopFolder
galleryProductPage
shoesProductPage
cafeRestaurantProductPage
homePage
checkoutPage
cartPage
shoesArticlePage
salonHubArticlePage
```

For this project, start with at least:

```text
homePage
```

Add every new page-like alias to that list.

Do not create the local Components folder manually as part of normal content creation. The handler owns it.

---

## 12. Umbraco 18 API guardrails

Do not use old Umbraco APIs from memory.

Use current v18 patterns:

```csharp
content.Parent()
content.Children()
IUmbracoDatabase... // not relevant unless writing repositories
```

Do not use:

```csharp
IPublishedContent.Parent
IPublishedContent.Children
GetAtRoot()
```

Use request-side root querying through:

```csharp
ContentAtRoot()
```

Avoid removed legacy API patterns:

- `UmbracoApiController` is removed.
- Use ASP.NET Core controllers with `[ApiController]` and `[Route]` for API surfaces.
- Migrations should use async migration bases if/when migrations are needed.
- Umbraco no longer uses Swashbuckle by default. Use `Microsoft.AspNetCore.OpenApi` if OpenAPI is ever needed.

---

## 13. Definition of done for structural changes

A page/component/template change is not structurally complete until all of this is true:

1. Content type alias follows the standard.
2. Content type is allowed under the correct parent.
3. Page-like types allow `pageComponentsFolder`.
4. Local/global folders allow the component type where appropriate.
5. Component type key is added to the correct picker filters.
6. Page-like type has both `components` and `globalComponents` properties.
7. Template alias matches the themed `.cshtml` filename.
8. Theme view is stored under `Views/Themes/<Theme>/`.
9. Component partial is under `Views/Themes/<Theme>/Components/`.
10. Component alias is registered in the theme component renderer map.
11. No same-named auto-generated view stub is left at top-level `Views/`.
12. `dotnet build` succeeds.

---

## 14. Auto-generated stub sweep

Umbraco can auto-write a top-level stub at `Views/{alias}.cshtml` when a template/content type is created.

Those stubs are usually 5–8 lines and look like:

```csharp
@inherits Umbraco.Cms.Web.Common.Views.UmbracoViewPage
@{
    Layout = null;
}
```

They are dead once a real theme-suffixed view exists.

After build/boot, sweep the top-level `Views/` folder:

```powershell
Get-ChildItem .\Views -File -Filter *.cshtml |
    ForEach-Object {
        $lineCount = (Get-Content -LiteralPath $_.FullName | Measure-Object -Line).Lines
        [PSCustomObject]@{ Name = $_.Name; Lines = $lineCount }
    } |
    Where-Object { $_.Lines -le 8 }
```

Delete only confirmed stubs that have a real themed counterpart.

The only allowed top-level `Views/` files are:

- intentionally shared/fallback views
- genuinely non-themed backoffice/admin views
- Umbraco-owned partial rendering paths

---

## 15. Copy-paste reference plan

When starting the real structure, copy these from the template repo and adapt namespaces:

```text
umbraco-template/Routing/ThemeViewLocationExpander.cs
umbraco-template/EventHandlers/ContentTypeEnsure.cs
umbraco-template/EventHandlers/PageComponentsFolderCreator.cs
```

Study and adapt these as examples:

```text
umbraco-template/EventHandlers/SiteRootTypeBootstrapper.cs
umbraco-template/EventHandlers/TemplateComposer.cs
umbraco-template/Ecommerce/EventHandlers/ShopContentTypeBootstrapper.cs
```

Study these for page/view/component structure:

```text
umbraco-template/Views/Themes/Corporate/_CorporateLayout.cshtml
umbraco-template/Views/Themes/Corporate/homePageCorporate.cshtml
umbraco-template/Views/Themes/Corporate/corporateArticlePage.cshtml
umbraco-template/Views/Themes/Corporate/Components/_CorporateComponentRenderer.cshtml
umbraco-template/Views/Themes/Corporate/Components/_CorporateHero.cshtml
```

---

## 16. What comes later

These are intentionally not part of this structural standard yet:

- CSS and design tokens
- final visual markup
- Tailwind class choices
- images and media handling
- ecommerce/checkout behavior
- booking behavior
- API surfaces
- delivery API
- tests

Structure first. Design later.

---

## 17. Current state of this repo

**Start with `docs/session-handoff.md`** — it is the snapshot of what exists, what was verified, and
what the remaining work is (also tracked as Jira stories VU-2…VU-9 under the VU-1 epic).

Implemented from §5, §6, §8, §9 and §10 of this doc. Verify with:

```powershell
dotnet build
dotnet run --project .\Varmelast.Umbraco.csproj --launch-profile "Umbraco.Web.UI"
curl.exe -k -s -o NUL -w "%{http_code} -> %{redirect_url}\n" https://localhost:44332/
```

`/` answers `302 -> /home`, and `/home` renders the themed page through
`Views/Themes/Varmelast/_VarmelastLayout.cshtml`.

Code:

```text
Program.cs                                          (registers ThemeViewLocationExpander)
Routing/ThemeViewLocationExpander.cs                (verbatim from umbraco-template)
Routing/ThemeFolders.cs                             (verbatim from umbraco-template)
EventHandlers/ContentTypeEnsure.cs                  (verbatim from umbraco-template, namespace swapped)
EventHandlers/PageComponentsFolderCreator.cs        (simplified: homePage only, no shop dependencies)
EventHandlers/SiteStructureBootstrapper.cs          (the smaller SiteStructureBootstrapper §6 asks for)
EventHandlers/SiteStructureComposer.cs              (registers both handlers)
```

Views:

```text
Views/siteRoot.cshtml                               (302 to the homePage child)
Views/Themes/Varmelast/_VarmelastLayout.cshtml
Views/Themes/Varmelast/homePageVarmelast.cshtml
Views/Themes/Varmelast/Components/_VarmelastComponentRenderer.cshtml
Views/Themes/Varmelast/Components/_VarmelastHero.cshtml
```

What `SiteStructureBootstrapper` seeds/heals on every boot (idempotent, log lines confirm):

```text
Content types   siteRoot, homePage, pageComponentsFolder, globalComponentsFolder,
                varmelastHeroComponent
Data types      Page Components Picker, Global Components Picker
                (Umb.PropertyEditorUi.ContentPicker - v18's MNTP UI alias, §10)
Templates       siteRoot, homePageVarmelast (gated on Views/Themes/Varmelast/ existing)
Content nodes   Varmelast (siteRoot) ─┬─ Home (homePage) ── Components
                                      └─ Global Components
```

Known, expected first-boot side effect: Umbraco auto-writes a 6-line stub at
`Views/{templateAlias}.cshtml` (`Views/homePageVarmelast.cshtml`). It is dead once the themed view
exists - sweep and delete it per §14. This has already been done once.

Next structural step, following §8: `varmelastArticlePage` (an `articlePageVarmelast` template with
`Views/Themes/Varmelast/articlePageVarmelast.cshtml`), plus its entry in
`PageComponentsFolderCreator._pageAliases` and `SiteStructureBootstrapper.ComponentAliases` if it
grows components of its own.
