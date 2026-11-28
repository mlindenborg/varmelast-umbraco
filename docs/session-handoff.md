# Session handoff — 2026-10-24

Read this first when continuing. It records what exists, what was verified, and what to do next.
The standing rules for new scaffolding live in `docs/umbraco-scaffolding.md` — that file stays the
entry point; this one is the snapshot of where we actually are.

---

## 1. Where we left off

The Varmelast content scaffold is **built, committed and pushed**, and the remaining work is
**written up as Jira stories under the epic**.

### Git

| Thing | Value |
|---|---|
| Branch | `main`, in sync with `origin/main` |
| Remote | `git@github.com:mlindenborg/varmelast-umbraco.git` |
| HEAD | `84393d7` — Merge remote-tracking branch 'origin/main' (ort strategy) |
| History | `63ec432` clean Umbraco project → `b6f7e83` scaffolding (14 files, 2547 insertions) → **`bb221a2`** your remote commit that **removed the credentials from the README** → `84393d7` merge |

That push was **rejected the first time** (you had pushed `bb221a2` in the meantime) and landed via
a merge, not a rebase. Nothing is left unpushed.

> The remote commit intentionally removed the admin email/password from the README. **Do not put
> them back.** They still live in the git-ignored `appsettings.Local.json`.

### Jira

- Site `https://pintle.atlassian.net`, **cloudId `f17e2d12-6ebb-41da-9e93-f73f351e943d`**, Jira read-write.
- **VU-1** — Epic "Scaffolding the structure in umbraco" (To Do, Medium, unassigned). Its own words:
  *"Build the overall structure and mechanish for the site. Tis include components folders, page
  templates, document type structure, translation, meta data etc."* (typos are the user's).
- **VU-2 … VU-9** — Stories parented to VU-1, all To Do, unassigned, labelled `scaffolding`, with
  story points set (`customfield_10016` — "Story point estimate"):

| Key | Story | Pts | Reference implementation to adapt |
|---|---|---|---|
| VU-2 | Meta data as default on every page type | 5 | `ContentTypeEnsure.EnsureMetaDataTabAsync` (already ported, not yet called) |
| VU-3 | Themed 404 page | 5 | `EventHandlers/NotFoundPageBootstrapper.cs` (547 ln) + `NotFoundPageContentFinder.cs` (52 ln) |
| VU-4 | Dynamic `/sitemap.xml` | 3 | `Controllers/SitemapController.cs` (189 ln) |
| VU-5 | `/robots.txt` | 1 | `Controllers/RobotsController.cs` (29 ln) |
| VU-6 | Install English + Danish and translate UI strings | 5 | `EventHandlers/DictionaryBootstrapper.cs` (1282 ln) + `.Danish.cs` (779 ln) |
| VU-7 | Danish and English versions of the content (culture-variant) | 8 | no reference — reference repo is single-culture |
| VU-8 | Article page type and template | 3 | §17 of the scaffolding doc |
| VU-9 | Definition-of-done sweep across the new views | 2 | §13/§14 of the scaffolding doc |

**Total 32 points.** None of it blocks the layout/component work — which is the point the user
asked for ("before we start building any layout based components").

---

## 2. What exists in the code

```
Program.cs                                    (ThemeViewLocationExpander registered after .AddWebsite())
Routing/ThemeViewLocationExpander.cs          (verbatim from umbraco-template)
Routing/ThemeFolders.cs                       (verbatim from umbraco-template)
EventHandlers/ContentTypeEnsure.cs            (verbatim, namespace swapped)
EventHandlers/PageComponentsFolderCreator.cs  (simplified: homePage only, no shop dependencies)
EventHandlers/SiteStructureBootstrapper.cs    (the main bootstrapper - creates/heals everything)
EventHandlers/SiteStructureComposer.cs        (registers both handlers)

Views/siteRoot.cshtml                         (302 to the homePage child, via UrlSegment)
Views/Themes/Varmelast/_VarmelastLayout.cshtml
Views/Themes/Varmelast/homePageVarmelast.cshtml
Views/Themes/Varmelast/Components/_VarmelastComponentRenderer.cshtml
Views/Themes/Varmelast/Components/_VarmelastHero.cshtml
```

Namespaces: `Varmelast.Umbraco.Routing`, `Varmelast.Umbraco.EventHandlers`.
Copied from `C:\Users\m_lin\Documents\Repos\umbraco-template` (Umbraco 18.0.2 — same 18 line as ours).

---

## 3. Verified state (not assumed — read out of the SQLite DB)

Content tree, exactly the shape in scaffolding §2:

```
Varmelast (siteRoot, id 1065, level 1, published)
├── Home (homePage, id 1066, level 2)
│   └── Components (pageComponentsFolder, id 1067, level 3)
└── Global Components (globalComponentsFolder, id 1068, level 2)   <- sibling of Home, not inside it
```

| Thing | Detail |
|---|---|
| Content types | `1058 siteRoot "Site Root"`, `1062 homePage "Page"`, `1060 pageComponentsFolder "Components"`, `1061 globalComponentsFolder "Global Components"`, `1064 varmelastHeroComponent "Hero (Varmelast)"` |
| Templates | `1059 siteRoot "Site Root"`, `1063 homePageVarmelast "Content Page (Varmelast)"` (**IsDefault** on homePage) |
| Pickers | `1056 Page Components Picker`, `1057 Global Components Picker` — both `Umbraco.MultiNodeTreePicker`, UI alias **`Umb.PropertyEditorUi.ContentPicker`** (v18's name; v17's was `...MultiNodeTreePicker`) |
| Picker filter | `442D52DF-20C7-40E7-B5CF-D14AD7FB02A5` = `varmelastHeroComponent`'s own key → it is **pickable**, not just creatable |
| homePage properties | `components` (Page Components), `globalComponents` (Global Components) |
| Hero properties | `heading` (mandatory), `bodyText`, `backgroundImage` |
| Allowed children | siteRoot→homePage, siteRoot→globalComponentsFolder, homePage→homePage, homePage→pageComponentsFolder, pageComponentsFolder→varmelastHeroComponent, globalComponentsFolder→varmelastHeroComponent |

Runtime behaviour verified:

- `/` → **302** → `/home`; `/home` → **200** rendered through `_VarmelastLayout.cshtml`; `/umbraco` → 200.
- **Three boots, three log lines** — first seeds (`Created the siteRoot content type` etc.), second and
  third are pure no-ops (no duplicates, no warnings). Idempotency is proven, not assumed.
- Publishing a page in the backoffice auto-creates its `Components` folder (seen live on a `test`
  page) — `PageComponentsFolderCreator` works end to end.

### How to re-verify

```powershell
dotnet build
dotnet run --project .\Varmelast.Umbraco.csproj --launch-profile "Umbraco.Web.UI"
curl.exe -k -s -o NUL -w "%{http_code} -> %{redirect_url}\n" https://localhost:44332/
```

`302 -> /home` is the check. In the boot log, the line to expect is
`SiteStructure: homePage, homePageVarmelast template, both component folders and 1 component type(s) ensured.`

### Getting at the database (for the next inspection)

The app holds `umbraco/Data/Umbraco.sqlite.db` open, so reading it live fails with a share
violation. Either copy `Umbraco.sqlite.db` **plus its `-wal`** (and skip the `-shm`, which can block
WAL recovery), or stop the app briefly. Reading the WAL only (ASCII search for aliases/GUIDs) works
well enough to confirm seeding.

Umbraco 18 table names differ from older docs: `cmsContentType`, `cmsContentNu`, `cmsTemplate`,
`cmsDocumentType`, `cmsPropertyType`, `cmsContentTypeAllowedContentType`; `umbracoContent` holds
`contentTypeId`; `umbracoNode` has `parentId` / `level` / `trashed`.

---

## 4. Decisions worth not re-litigating

1. **Component availability is two separate gates.** Allowed under a Components folder makes it
   *creatable*; the picker data type's `Filter` makes it *pickable*. Both are enforced by
   `SiteStructureBootstrapper` — a component missing from one of them silently does nothing.
2. **Theme selection is folder presence** (`ThemeFolders.ThemeExists`). Template creation is gated
   on `Views/Themes/<Theme>/` actually existing, so a deployment that ships no theme folder
   advertises no template with no view behind it.
3. **Picker data types are created before any content type**, or a type silently ends up with no
   Components tab.
4. **Publishing must pass `Constants.Security.SuperUserKey` and `Constants.System.InvariantCulture`**
   (`"*"`) — an empty culture list or `Guid.Empty` reports success but publishes nothing.
5. **Translation was split in two**: VU-6 (install languages + translate chrome/UI strings) and
   VU-7 (culture-variant page content). Merging them would have hidden the risk in one 13-point
   blob. VU-6 first, VU-7 after.
6. **Umbraco 18 API guardrails** (scaffolding §12): no `IPublishedContent.Parent` / `.Children()`
   properties, no `GetAtRoot()` — use `content.Parent()`, `content.Children()`,
   `ContentAtRoot()`, `IDocumentNavigationQueryService.TryGetRootKeys`. Attribute-routed
   `[ApiController]` for API surfaces.

---

## 5. Environment facts

| Thing | Value |
|---|---|
| Umbraco / framework | 18.2.1 / net10.0 |
| Package management | CPM (`Directory.Packages.props`) |
| Database | SQLite, `umbraco/Data/Umbraco.sqlite.db` (git-ignored) |
| URLs | `https://localhost:44332/`, `http://localhost:30908/` |
| Run | `dotnet run --project .\Varmelast.Umbraco.csproj --launch-profile "Umbraco.Web.UI"` |
| Credentials | git-ignored `appsettings.Local.json` only — **never write a credential into any tracked file, PR body or commit message; this repo is public**. A previous version of this line held the admin password and it had to be scrubbed. If you rotate again, update `appsettings.Local.json`, not this file. |
| Jira MCP | added globally to `~/.config/opencode/opencode.jsonc` → `https://mcp.atlassian.com/v2/mcp`. Note `/sse` and `/v1` are retired; use `/v2/mcp` |
| Jira auth | cloudId `f17e2d12-6ebb-41da-9e93-f73f351e943d`, your accountId `5af2982d8246c72ec55b3abf` |
| Jira gotchas | `compact` view omits `parent` and custom fields — read them with `fields: [..., "parent", "customfield_10016"]` + `view: "evidence"`. JQL reads are cheap; semantic Rovo search costs up to 10 credits |

---

## 6. Where the stories stand

- **VU-2 meta data — done.** `EnsureMetaDataTabsAsync` ports `EnsureMetaDataTabAsync`; the layout
  renders title / description / keywords / robots / canonical; `EffectiveMetaRobots` does the
  inherit walk. Also: new pages now get `Inherit` stamped on `metaRobots` (Umbraco 18 has no
  `PropertyType.DefaultValue`, so it is stamped on the node by `PageComponentsFolderCreator`).
- **VU-4 sitemap — done.** Real `/sitemap.xml` walker: absolute URLs, real `lastmod`, depth-based
  priority, noindex pages skipped.
- **VU-5 robots.txt — done.** Dead `/checkout`, `/cart`, `/api/` rules removed.
- **VU-3 404 — done.** `notFoundPage` type + node + `NotFoundPageContentFinder`; unmatched URLs
  return a real 404 with the editor-editable page.
- **VU-6 (languages + dictionary), VU-7 (culture-variant content), VU-8 (article page), VU-9
  (DoD sweep) — not started.**

Next: VU-6, or VU-8 if you want another page type first.



## 7. Open questions for the user

- Are the Danish/English versions **content-level** differences (then VU-7 is essential) or only the
  surrounding chrome (**then VU-6 alone covers it**)?
- Should the VU-2…VU-9 stories be assigned to you and ranked on board 76's backlog? They are
  currently unassigned and unordered, matching the epic.
- Rotate the local admin password?
