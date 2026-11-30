# Article page parity check (VU-39)

`tools/parity-check.cs` compares two HTML documents and prints every difference as a CSS path
with an expected and an actual value. It is the machine-checkable "identical" for the article
page epic: markup, text and attributes, not just the rendered pixels.

## Running it

From the repository root:

```powershell
# Compare the local site against the committed Sitecore snapshot
dotnet run --file tools/parity-check.cs -p:ManagePackageVersionsCentrally=false -- https://localhost:44332/lastfordeling/hvad-er-lastfordeling

# Only the number of differences left to fix (exit code 1 when any remain)
dotnet run --file tools/parity-check.cs -p:ManagePackageVersionsCentrally=false -- https://localhost:44332/lastfordeling/hvad-er-lastfordeling --quiet

# Compare two local files instead of a URL
dotnet run --file tools/parity-check.cs -p:ManagePackageVersionsCentrally=false -- <actual.html> [<expected.html>]

# The script's own checks (13, against the committed snapshot)
dotnet run --file tools/parity-check.cs -p:ManagePackageVersionsCentrally=false -- --self-test
```

- `<actual>` is the page to check. It defaults its expected side to
  `docs/reference/sitecore/lastfordeling-hvad-er-lastfordeling.html` unless a second path is given.
- Exit codes: `0` nothing to fix, `1` differences remain, `2` bad arguments or a load failure.
- `-p:ManagePackageVersionsCentrally=false` is required because the repo uses Central Package
  Management. The script pulls **HtmlAgilityPack 1.13.0**, which Umbraco.Cms already brings in
  transitively, so nothing is added to the project's package graph — no `PackageVersion` entry
  needed in `Directory.Packages.props`.

The script is **not** part of the site build. It lives in `tools/` and is run explicitly; the
csproj excludes it from compilation because its `#:package` directive is only valid for
file-based programs.

## The reference snapshot

`docs/reference/sitecore/lastfordeling-hvad-er-lastfordeling.html` is raw view-source HTML
(curled, not a browser-rendered DOM) captured on 2026-11-30 from
<https://www.varmelast.dk/lastfordeling/hvad-er-lastfordeling>. To refresh it, replace the file
and re-run `--self-test`: the snapshot has to agree with itself for any story to make progress
against it.

## What it ignores (normalisation)

| Rule | Why |
|---|---|
| HTML comments, including the `<!-- START Sitecore debug info -->` block after `</html>` | Sitecore debug output, never rendered. HtmlAgilityPack also never parses the IE `< 10` `browserupgrade` conditional comment into elements. |
| Whitespace-only text nodes | Indentation and line breaks in the source markup are not rendering differences. |
| Attribute order | Same attributes in a different order render identically. |
| Entity form (`&#230;` vs `æ`) | The same character, written differently. |
| `hash` on `/-/media/…` URLs | Sitecore's image signing; the Umbraco side has no such hash. The other parameters (`h`, `w`, `iar`) are **kept** — they define the actual crop. |
| GUIDs in asset file names (`app.varmelast.<guid>.css`) | Sitecore build artefacts; the Umbraco copy has none. |
| `<script>` compared by `src` only | Inline script bodies cannot match between two different stacks and carry no visible difference. |

## Allowed differences

The allowed list in the script starts **empty**, and that is deliberate. The three the story
names — debug comments, the IE conditional comment, asset GUIDs — never reach the diff at all,
so listing them would claim the mechanism works when it does nothing.

The first entry goes in when open question 4 (the entity-encoded `<br>` line breaks in the
header's `<small>` block) or open question 5 (the clicky analytics script that loads before
consent) is decided. An entry is a CSS path prefix plus a one-line reason, printed under the
difference it covers.