# Varmelast Umbraco

Clean local Umbraco CMS installation.

## Version

- Umbraco CMS: `18.3.2`
- Target framework: `.NET 10.0`
- Package management: Central Package Management
- Development database: **SQL Server 2022 Express** — a local named instance (VU-66), with the
  Docker container as the fallback. SQLite was retired in VU-10.

## Run

The database first. Two options, both SQL Server 2022 Express:

**Local instance — the default, VU-66.** Install once (one UAC click, ~15 minutes), then never
think about it again:

```powershell
scripts\install-sql-express.ps1
```

That installs the `SQLEXPRESS` named instance on TCP **14333** with SQL authentication, and is
idempotent — running it again on an installed instance is a no-op. The sa password it sets is the
one already in the git-ignored `appsettings.Local.json`.

**Docker container — the fallback:**

```powershell
docker run -d --name varmelast-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=<pwd> -e MSSQL_PID=Express -p 127.0.0.1:14330:1433 mcr.microsoft.com/mssql/server:2022-latest
```

Both use a port other than `1433`, because `1433` is already taken by `umbraco-tenants-mssql`, the
shared database server belonging to the `umbraco-easygo` project. Do not take that port.

Then:

```powershell
dotnet run --project .\Varmelast.Umbraco.csproj --launch-profile "Umbraco.Web.UI"
```

The heat-data endpoints proxy to a second service, the heat-data API in
`..\pintle-varmelast-heat-data`. It is not started for you:

```powershell
scripts\start-heat-data-api.ps1
```

That needs the .NET Core 3.1 runtime (the API targets netcoreapp3.0 and cannot run on the .NET 10
SDK alone) and points itself at the local database through its own
`appsettings.Development.json`. Without it the site serves heat-data from production instead, which
is the default below.

Default local URLs:

- Frontend: `https://localhost:44332/`
- Backoffice: `https://localhost:44332/umbraco`

The install is intentionally clean: no starter kit, no published content.

## Scaffolding standard

`docs/umbraco-scaffolding.md` is the standard every document type/template/page/component follow
here. Read it before adding structure. It mirrors the working `umbraco-template` repo in this
solution's environment, with the Umbraco 18 API guardrails it documents.

## Content structure

The whole site scaffold is created in code on first boot by
`EventHandlers/SiteStructureBootstrapper.cs` (idempotent - a restart re-heals, never duplicates):

```text
Varmelast (siteRoot)
├── Home (homePage)
│   ├── Components           <- page-local components
│   └── 404 Page             <- custom 404, editor-editable
└── Global Components        <- components shared across every page
```

On top of that it creates:

- content types `siteRoot`, `homePage` (alias, display name `Page`), `pageComponentsFolder`,
  `globalComponentsFolder`, `notFoundPage`, `varmelastHeroComponent`
- templates `siteRoot`, `homePageVarmelast`, `notFoundPageVarmelast` (allowed and default on
  their types)
- data types `Page Components Picker`, `Global Components Picker`
- the Meta Data tab with `Inherit` stamped as the default for new pages
- allowed children, the page `Components` tab (`components` / `globalComponents`)

A page only renders components picked in its own Components tab - page-local first, then global -
through one theme renderer: `Views/Themes/Varmelast/Components/_VarmelastComponentRenderer.cshtml`.
`Routing/ThemeViewLocationExpander.cs` is what makes those theme-folder views resolve; it is
registered in `Program.cs` after `.AddWebsite()`.

Publishing any `homePage` node also creates its local `Components` folder
(`EventHandlers/PageComponentsFolderCreator.cs`), and stamps `Inherit` into its Meta Robots
dropdown (Umbraco 18 has no `PropertyType.DefaultValue`).

SEO surfaces: `/sitemap.xml` (absolute URLs, real `lastmod`, depth-based priority, noindex pages
skipped) and `/robots.txt`.

## Adding a component or page type

Follow `docs/umbraco-scaffolding.md` sections 8 and 9. In short: alias it
`varmelast<Name>` / `varmelastArticlePage`, create the type through an `Ensure*` in
`SiteStructureBootstrapper`, allow it under the right parent, add its key to both picker filters,
add its partial under `Views/Themes/Varmelast/Components/` as `_Varmelast<Name>.cshtml`, and
register the alias in the theme component renderer map. Add new page-like aliases to
`PageComponentsFolderCreator._pageAliases` too, or those pages get no Components folder and no
`Inherit` default.

## Local unattended install credentials

The SQL Server connection string and the unattended install credentials live in the git-ignored:

```text
appsettings.Local.json
```

To point the app at a different database, change only its `umbracoDbDSN` there:

- local Express instance (VU-66): `Server=localhost\SQLEXPRESS,14333`
- Docker container: `Server=127.0.0.1,14330`

It also carries `HeatData:ApiHost`, which decides which heat-data API the site calls. A local value
(`https://localhost:5001`) overrides the siteRoot Site Settings tab's `heatDataApiHost`, so local
development does not have to edit shared content and then accidentally ship that edit. Change these
before using this setup anywhere other than local development.

## Notes

- SQLite is fully removed — no `Umbraco.Cms.Persistence.Sqlite` reference, no SQLite connection
  strings, no `|DataDirectory|` paths.
- The Docker database lives entirely in the container's volume. On the local Express instance the
  database lives inside the SQL Server instance itself, so removing it means dropping the database
  in SQL Server rather than resetting a Docker volume.
- Logs are generated under `umbraco/Logs/` and are ignored by Git.
- Umbraco auto-writes dead 6-line stubs at `Views/{templateAlias}.cshtml` whenever a template is
  created. Sweep them per scaffolding doc section 14 - the themed counterpart always wins.