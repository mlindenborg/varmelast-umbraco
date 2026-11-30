# Theme assets downloaded from the live site (VU-40)

These are the live <https://www.varmelast.dk> site's own compiled bundles, copied here so the
Umbraco site renders identically without depending on the Sitecore build. Story
[VU-40](https://pintle.atlassian.net/browse/VU-40) picked **Option A** (use the compiled files) over
Option B (port the SCSS): it gives identical rendering immediately and removes the dependency on
`pintle-veks-sitecore-solutions-ui/Themes/src/sass`, which nobody has working access to. Option B
stays open and would replace these files with editable sources.

**Downloaded 2026-11-30.** Source URLs are the live page's own `<link>`/`<script>` tags, with the
Sitecore build GUID removed from the file names so refreshes do not churn the paths.

| File | Source | Size |
|---|---|---|
| `css/themes/app.varmelast.css` | `https://www.varmelast.dk/assets/css/themes/app.varmelast.6b2979e7-45c4-4271-cd9e-25683e6f39d5.css` | 220,163 B |
| `js/themes/app.js` | `https://www.varmelast.dk/assets/js/themes/app.6b2979e7-45c4-4271-cd9e-25683e6f39d5.js` | 325,294 B |
| `images/themes/icon<n>.varmelast.png` | `https://www.varmelast.dk/assets/images/themes/icon<n>.varmelast.<guid>.png` | 26,690 B total |
| `images/themes/favicon.varmelast.ico` | `https://www.varmelast.dk/assets/images/themes/favicon.varmelast.<guid>.ico` | 1,418 B |

The GUID `6b2979e7-45c4-4271-cd9e-25683e6f39d5` was in every URL above.

Only the GUID segment is dropped. The parity check's normalisation removes exactly that
(`app.varmelast.<guid>.css` becomes `app.varmelast.css`), so the `.varmelast` theme segment stays
in the file name - `icon57.varmelast.png`, `favicon.varmelast.ico`. VU-40 first stripped it too,
which VU-41's parity check then reported as a difference on every icon href, so the names here are
the corrected ones.

## What is in the bundles

- **CSS**: `normalize.css v8.0.0` (MIT, github.com/necolas/normalize.css) + the theme's own styles +
  **Foundation 6.6.1**. It already carries the full base layer - box-sizing reset, `body` typography
  with Fira Sans, the `h1`-`h6` scale (same values, same 760px breakpoint) and the Foundation grid,
  which is why the corresponding rules were deleted from `wwwroot/css/themes/varmelast.css`.
- **JS**: jQuery + Foundation 6.6.1 with Equalizer and Toggler/Triggers. It self-initialises on
  document ready (`$(function(){$(document).foundation(), …})`), which is also what removes the
  `no-js` class from `<html>`. It never *adds* a `js` class, so the layout's inline script that adds
  `js` has to stay for the in-house header's burger menu.

## Refreshing

Re-curl the URLs above, drop the GUID from the file name, and keep the table current. Then re-run
the parity check, because the compiled sheet is the reference for every component markup:

```powershell
dotnet run --file tools/parity-check.cs -p:ManagePackageVersionsCentrally=false -- https://localhost:44332/lastfordeling/hvad-er-lastfordeling
```