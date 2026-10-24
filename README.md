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
