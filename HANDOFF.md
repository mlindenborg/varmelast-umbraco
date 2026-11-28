# Handoff: varmelast.dk Sitecore -> Umbraco migration

Written 2026-11-28 from a planning session in claude.ai. Read this first, then
`docs/session-handoff.md` and `docs/umbraco-scaffolding.md` in the repo. Where this file and the
repo disagree about code, the repo wins. Where they disagree about status, check the code and
git log, then update whichever is stale.

## 1. Goal

Rebuild https://www.varmelast.dk/ (currently Sitecore) in Umbraco, **1-to-1**: no redesign, no new
content, same URLs, same look. Danish is the default language, English lives under `/en`.

- Repo: https://github.com/mlindenborg/varmelast-umbraco (public)
- Stack: Umbraco 18.3.2, .NET 10, Central Package Management, SQL Server in Docker for local dev
- Jira: https://pintle.atlassian.net, project VU, board 76 (cloudId `f17e2d12-6ebb-41da-9e93-f73f351e943d`)
- Local URLs: https://localhost:44332/ and https://localhost:44332/umbraco

## 2. Rules for working in this repo

- The repo's own `AGENTS.md` defines the working style and git workflow. Follow it. In short:
  branch off the latest `origin/main` before writing code, one branch per Jira story, review your
  own diff, open a PR, and **merge only after the user says so**.
- `docs/umbraco-scaffolding.md` is the standard for every document type, template and component.
  Section 9 is the checklist for a new component. A component that is missing from either the
  allowed-children list or the picker filter, or from the renderer map, silently does nothing.
- Umbraco 18 API guardrails are in scaffolding section 12 (no `IPublishedContent.Parent`/`.Children()`
  properties, no `GetAtRoot()`).
- The site structure is created **in code** by `EventHandlers/SiteStructureBootstrapper.cs`, and it
  must stay idempotent. Do not build structure by clicking in the backoffice.
- **Secrets:** never commit credentials, API client secrets or connection strings. The repo is
  public. `appsettings.Local.json` is git-ignored and is the place for local secrets.
  See the security note in section 8.

## 3. First task: apply and verify the Key Figures patch (VU-32)

`vu-32-key-figures.patch` (in this package) adds the Key Figures component. It was written without
a compiler, so **it has never been built**. It applies cleanly to `main` at commit `8aa7a51`.

```
git fetch origin
git checkout -b vu-32-key-figures origin/main
git apply vu-32-key-figures.patch
dotnet build
```

Then fix any compile errors (most likely in `EnsureKeyFiguresComponentTypeAsync`, which copies the
pattern of `EnsureHeroComponentTypeAsync`), start the SQL container and the site, and check:

1. Boot log contains `Created the varmelastKeyFiguresComponent content type.` once, and nothing
   on the second boot (idempotency).
2. In the backoffice, `Key Figures (Varmelast)` can be created in a Components folder and picked in
   a page's Components tab.
3. A Home page with the component picked renders it on `/home`.

What the patch contains:

| File | Change |
|---|---|
| `EventHandlers/SiteStructureBootstrapper.cs` | alias added to `ComponentAliases`, `EnsureKeyFiguresComponentTypeAsync` added |
| `Views/Themes/Varmelast/Components/_VarmelastKeyFigures.cshtml` | new partial |
| `Views/Themes/Varmelast/Components/_VarmelastComponentRenderer.cshtml` | renderer map entry |
| `wwwroot/css/themes/varmelast.css` | key figures styles |

Known shortcuts, both intentional:
- Three fixed figure pairs (`figure1Value` .. `figure3Label`) instead of a Block List. Marked with a
  `shortcut:` comment. Upgrade to a Block List if a page needs a different count.
- `introText` is a plain Textarea. The live intro has an inline link ("Hvad er lastfordeling?"),
  which plain text cannot carry. A rich text property would fix this.

**The CSS in this patch is an approximation, not a port.** See section 6.

## 4. What the live site contains (homepage, as fetched 2026-11-28)

Navigation: Lastfordeling, Fjernvarmesystemet, Samspil med sektorer, Om Varmelast, EN (`/en`).

Homepage blocks, top to bottom. Component names in brackets are the Jira stories that probably
cover them. **The first pass of this mapping was a guess from the rendered text. It is now confirmed
against `Themes/src/layouts/pages/home-varmelast.html`**, which composes exactly these, in this order:

```
hero → split-box-6-6 → split-text-box → split-box-3-3-3-3 → split-text-box (padding-bottom)
→ key-figures → partners → hero (again) → split-box
```

Two things that source page settles:

- **`split-box-6-6` and `split-box-3-3-3-3` are one component** (`split-box`) with a different child
  count — 2 columns vs 4. Do not build them as separate content types.
- **The hero appears twice**, so a page must be able to pick the same component more than once.

1. Image + kicker + heading + short text + "read more" link, repeated four times
   (Hvad er lastfordeling / Daglige varmeplaner / Transmissions- og distributionsnet /
   Revisionsplan 2026). [probably Split Box / Split Text Box, VU-30, VU-31]
2. Revisionsplan block links to a PDF under `/-/media/varmelast/dokumenter/revisionsplaner/`.
   [needs a document/download component, no story exists]
3. "Interaktivt oversigtskort" teaser: large image, heading, text, button to
   `/fjernvarmesystemet/oversigtskort`. [CTA, VU-27, or a teaser]
4. "Nøgletal": heading, intro text, three figures: `500.000` Gennemsnitlige husstande,
   `32 - 34` PJ/år, `25%` af varmeforbruget i Danmark. [Key Figures, VU-32, patch above]
5. "Om Varmelast / Historien kort": image, text, link to `/om-varmelast/historien-kort`.
6. "Parterne bag samarbejdet": three logos linking out to ctr.dk, hofor.dk, veks.dk. [Partners, VU-33]
7. Footer: Varmelast, Stæhr Johansens Vej 38, 2000 Frederiksberg, T: 29 36 88 44,
   vagt@varmelast.dk, links Cookies and Kontakt. [VU-36]
8. Cookie consent banner: Danish text, buttons "Tillad alle cookies" / "Tillad valgte cookies" /
   "Vis detaljer" / "Skjul detaljer". Only necessary cookies are really used; a statistics category
   exists in the UI. Consent is stored in `cookie_consent_information` (6 months). [VU-37]
   The Sitecore-specific cookies (`SC_ANALYTICS_GLOBAL_COOKIE`, `ASP.NET_SessionId`, `shell#lang`,
   `varmelast_dk#lang`) will not exist after the migration; update the cookie descriptions rather
   than copying them.

Other URLs seen: `/lastfordeling`, `/lastfordeling/hvad-er-lastfordeling`, `/lastfordeling/varmeplaner`,
`/fjernvarmesystemet`, `/fjernvarmesystemet/transmissions--og-distributionsnet` (note the double
hyphen), `/fjernvarmesystemet/oversigtskort`, `/samspil-med-sektorer`, `/om-varmelast`,
`/om-varmelast/historien-kort`, `/om-varmelast/cookies`, `/om-varmelast/kontakt`, `/en`.
This is not a complete sitemap. Get the full URL list from the live `/sitemap.xml` before planning redirects.

Media is served from Sitecore as `/-/media/...` with resize parameters
(`?h=308&iar=0&w=770&hash=...`). Images must be imported into the Umbraco media library, and the
old `/-/media` paths either redirected or kept working.

Page meta: title "Varmelast - Planlægning varmeproduktion til fjernvarmeforsyning"; description
"Varmelast planlægger varmeproduktion til fjernvarmeforsyning i 17 kommuner i hovedstadsområdet."

## 5. Jira state on 2026-11-28 and what to fix

Epics and stories (all unassigned). Status in brackets.

- **VU-1** Scaffolding the structure in umbraco [In Progress]
  - VU-2 Meta data on every page type [In Progress], VU-3 Themed 404 [To Do], VU-4 /sitemap.xml [Done],
    VU-5 /robots.txt [To Do], VU-6 Install English + Danish, translate UI strings [To Do],
    VU-7 Danish/English content, culture-variant [To Do], VU-8 Article page type [To Do],
    VU-9 Definition-of-done sweep [To Do]
- **VU-10** Migrate to SQL Express [To Do], no stories
- **VU-11** page type (page) [To Do], empty epic
- **VU-13** Migrate Sitecore UI components to Umbraco [To Do]
  - VU-14, VU-15 (test stories), VU-16..26 (Breadcrumb, Partners, Partners List, Search Results, FAQ;
    several duplicated), VU-27 Call-to-Action, VU-28 Footer, VU-29 Hero, VU-30 Split Box,
    VU-31 Split Text Box, VU-32 Key Figures, VU-33 Partners (all To Do)
- **VU-34** Site chrome: header, navigation, footer, cookie consent [To Do]
  - VU-35 header/navigation, VU-36 footer, VU-37 cookie consent (all To Do)

**Status looks stale against the repo. Verify each in code, then transition:**
- VU-3 (404) and VU-5 (robots.txt): `docs/session-handoff.md` says both are done.
- VU-2 (meta data): the same handoff says done, Jira says In Progress.
- VU-29 (Hero): PR #6 `vu-29-hero-component` is merged.
- VU-10 (SQL Express): the README says the migration from SQLite happened.

**Duplicates and leftovers (ask the user before closing anything):**
- Breadcrumb: VU-16, VU-17, VU-22, VU-26 are the same story.
- Partners List: VU-19 and VU-23. Search Results: VU-20 and VU-24. FAQ: VU-21 and VU-25.
- VU-14 and VU-15 are test stories ("ADF format fix", "file payload").
- VU-18 (Migrate Partners) overlaps VU-33 (Port the Partners component).
- VU-28 (Footer component) overlaps VU-36 (Port the footer to the layout).
- VU-11 is an empty epic.
- VU-20/24 Search Results, VU-21/25 FAQ and VU-16.. Breadcrumb were not seen on the homepage. Check
  whether they exist on other pages of the live site before building them.

**Stories that do not exist yet but are needed for a 1-to-1 migration:**
1. URL inventory and redirect map from Sitecore to Umbraco (keep every URL or 301 it).
2. Media import (`/-/media/...` to the Umbraco media library, plus legacy path handling).
3. Content migration of the existing pages (the component stories build the pieces only).
4. Interactive overview map page (`/fjernvarmesystemet/oversigtskort`), likely custom JS or an embed.
5. Document list / PDF downloads (revision plans).
6. A teaser block for the image + text + link pattern, if Split Box does not cover it.

## 6. The Sitecore front-end source — we have it

The Sitecore design repo **is on this machine**:
`C:\Users\m_lin\Documents\Repos\pintle-veks-sitecore-solutions-ui` (no `.git` — a copy that lost its
metadata, so no history and no Bitbucket link).

Everything needed for a faithful port lives there:

- `Themes/src/sass/components/_<component>.scss` — the styles per component
- `Themes/src/sass/abstracts/variables/_varmelast.scss` — the design tokens (copy verbatim, never
  re-pick a hex value)
- `Themes/src/sass/base/` — header, footer, cookie-policy, icomoon
- `Themes/src/layouts/components/` and `layouts/pages/` — markup and page compositions
- `Themes/src/js/` — `_nav.js` (burger), `_cookies-consent.js`, `_accordion.js`, etc.

**Port, do not invent.** The conversion rules already used (and recorded in the PR bodies) are:
Foundation `breakpoint()` → plain media queries (small only 639px, medium up 640px, large down
1023px); `rem-calc(n)` → `n/16` rem, keeping the original in a trailing comment; tokens into `:root`
in `wwwroot/css/themes/varmelast.css`.

**An earlier version of this handoff said the repo was unavailable and every CSS beyond the Hero was
guesswork. That was wrong and cost real effort** — one agent pasted `rem-calc()` calls into CSS, which
browsers drop as invalid declarations, so that component's font sizes silently fell back to inherited.
Verify any file against the source before styling from it.

## 7. Suggested order of work

1. Apply and verify the Key Figures patch (section 3), open the PR.
2. Clean Jira (section 5) with the user's approval, and add the missing stories.
3. Obtain the Sitecore SCSS and renderings (section 6).
4. Build the remaining homepage components in order: teaser/Split Box, Partners, Footer, header and
   navigation, cookie consent. One story, one branch, one PR each.
5. Languages (VU-6, then VU-7). The open question from `docs/session-handoff.md` still stands:
   are the Danish and English versions content-level differences, or only the surrounding chrome?
   Look at the live `/en` site to find out.
6. URL inventory, redirects, media import, content migration.

## 8. Security note: credentials in the public repo

This repo is **public** (`gh repo view --json isPrivate` → `false`).

A previous version of `docs/session-handoff.md` carried the local admin email and password in plain
text, and an older README commit also held credentials. Both are handled:

- The credentials were removed from `docs/session-handoff.md`; the line now points at
  `appsettings.Local.json` (git-ignored) and states the rule instead of repeating the secret.
- The admin password that leaked is **retired** — the install was migrated to SQL Server and the
  password replaced, so the exposed value should no longer work anywhere.
- The SQL Server SA password was introduced after the migration and has **never** been committed; it
  lives only in `appsettings.Local.json`.

Still true, and the reason to keep this section: **do not repeat a credential in a new file, PR
description or commit message.** If you rotate again, update `appsettings.Local.json`, not a doc.

## 9. Optional: Umbraco MCP for inspecting the local site

Umbraco ships an MCP server (`@umbraco-cms/mcp-dev`) that talks to the Management API through an
API user. If the user wants it in OpenCode, it goes in `~/.config/opencode/opencode.jsonc`
(global, not the repo) under `mcp`:

```jsonc
"umbraco": {
  "type": "local",
  "command": ["cmd", "/c", "npx", "-y", "@umbraco-cms/mcp-dev"],
  "enabled": true,
  "environment": {
    "UMBRACO_CLIENT_ID": "<api user id>",
    "UMBRACO_CLIENT_SECRET": "<secret, never commit>",
    "UMBRACO_BASE_URL": "https://localhost:44332"
  }
}
```

The package tag for Umbraco 18 has **not been verified**; check Umbraco's MCP docs if it fails.
Use a dedicated API user with minimal permissions. Structure still belongs in code.

## 10. What is unverified

- The Key Figures patch: never compiled or run.
- The homepage-block to Jira-story mapping in section 4.
- Whether Breadcrumb, Search Results, FAQ and Call-to-Action exist on the live site.
- The Umbraco MCP package version for Umbraco 18.
- Any visual detail beyond the Hero.
