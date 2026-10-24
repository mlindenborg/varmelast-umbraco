# Varmelast Umbraco

Clean local Umbraco CMS installation.

## Version

- Umbraco CMS: `18.2.1`
- Target framework: `.NET 10.0`
- Package management: Central Package Management
- Development database: SQLite

## Run

```powershell
dotnet run --project .\Varmelast.Umbraco.csproj --launch-profile "Umbraco.Web.UI"
```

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
│   └── Components           <- page-local components
└── Global Components        <- components shared across every page
```

On top of that it creates:

- content types `siteRoot`, `homePage` (alias, display name `Page`), `pageComponentsFolder`,
  `globalComponentsFolder`, `varmelastHeroComponent`
- templates `siteRoot` and `homePageVarmelast` (allowed and default on `homePage`)
- data types `Page Components Picker` and `Global Components Picker`
- allowed children, the page `Components` tab (`components` / `globalComponents`)

A page only renders components picked in its own Components tab - page-local first, then global -
through one theme renderer: `Views/Themes/Varmelast/Components/_VarmelastComponentRenderer.cshtml`.
`Routing/ThemeViewLocationExpander.cs` is what makes those theme-folder views resolve; it is
registered in `Program.cs` after `.AddWebsite()`.

Publishing any `homePage` node also creates its local `Components` folder
(`EventHandlers/PageComponentsFolderCreator.cs`).

## Adding a component or page type

Follow `docs/umbraco-scaffolding.md` sections 8 and 9. In short: alias it
`varmelast<Name>` / `varmelastArticlePage`, create the type through an `Ensure*` in
`SiteStructureBootstrapper`, allow it under the right folder, add its key to both picker filters,
add its partial under `Views/Themes/Varmelast/Components/` as `_Varmelast<Name>.cshtml`, and
register the alias in the theme component renderer map. Add new page-like aliases to
`PageComponentsFolderCreator._pageAliases` too, or those pages never get a Components folder.

## Local unattended install credentials

Local unattended install credentials are stored in the git-ignored:

```text
appsettings.Local.json
```

Log in with:

- Email: `admin@varmelast.local`
- Password: `Varmelast!2026dev`

Change these before using this setup anywhere other than local development.

## Notes

- SQLite database files are generated under `umbraco/Data/` and are ignored by Git.
- Logs are generated under `umbraco/Logs/` and are ignored by Git.
- The SQLite connection string intentionally does not use `Cache=Shared`, following Umbraco's SQLite guidance.
