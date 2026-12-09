# GitHub Dashboard

A WPF dashboard for frequently used repository links: GitHub workflows, issues and pull requests, plus external documentation, packages and hosting pages. Each repository configures its tile with `github-dashboard.json` in its root.

## Run

Requires Windows and the .NET 11 SDK. Open `GitHubDashboard.slnx` in Visual Studio and set `GitHubDashboard.App` as the startup project, or run:

```powershell
dotnet run --project .\GitHubDashboard.App\GitHubDashboard.App.csproj
```

Choose the base folder containing your repository folders. Only immediate child folders are inspected; the base folder itself and deeper descendants are not scanned. Folders without a dashboard file are omitted. Invalid or unreadable dashboard files appear as tiles with an error rather than stopping other discoveries.

Enter a **Default owner** and click **Apply owner**. A nonblank `RepositoryMetadata.Owner` always takes precedence. Links are grouped by `LinkType` and open in your default browser; invalid links are disabled with an explanation in their tooltip.

## Repository configuration

For a repository folder named `my-repo`:

```json
{
  "Owner": "my-organization",
  "InternalLinks": [
    { "Text": "Actions", "Href": "actions", "LinkType": "Unspecified" },
    { "Text": "Issues", "Href": "issues" },
    { "Text": "Pull requests", "Href": "pulls" }
  ],
  "ExternalLinks": [
    { "Text": "Documentation", "Href": "https://example.com/docs" },
    { "Text": "Package", "Href": "https://www.nuget.org/packages/my-package", "LinkType": "NuGet" },
    { "Text": "Hosting dashboard", "Href": "https://example.com/admin", "LinkType": "Hosting" }
  ]
}
```

Omit `Owner` (or use null/blank) to use the app's default owner. Property names are case-insensitive. `LinkType` accepts `Unspecified`, `Healthcheck`, `Version`, `NuGet` or `Hosting`; numeric enum values are also accepted. Omitted link arrays default to empty; use `[]`, not null. Internal `Href` values must be relative paths inside the repository and resolve to `https://github.com/{owner}/{folder-name}/{Href}`. External links must be absolute HTTP/HTTPS URLs without credentials. `IDECommand` is reserved metadata and is not executed by this version.

### Default-owner warnings

When a default owner is used, the app compares it with the local GitHub `origin` in `.git/config` (including worktree pointers). A mismatch shows a warning with the origin owner; the app does not silently override your choice. Set `Owner` in that repository's JSON, or change the default and click **Apply owner**. Missing/invalid owners disable internal links. Missing or unsupported origins show an unverified-owner warning.

This check is local and offline: it does not confirm that the GitHub repository exists or that you can access it. A renamed/deleted/private repository may still produce a GitHub 404 in your browser. External links remain usable regardless of the owner.

## Cache and rescanning

Discoveries, parsed metadata, origin information, base folder and default owner are saved to `%LOCALAPPDATA%\GitHubDashboard\discoveries.json`. Startup loads this snapshot without scanning repositories. **Rescan** refreshes the selected base folder and replaces the cached discoveries, removing tiles for deleted dashboard files. Choosing a new folder scans it immediately. Applying an owner updates cached tiles without rescanning.

Unreadable caches and failed writes are reported explicitly. A failed root scan preserves the previous discoveries; individual repository errors are shown on their tiles. Changes on disk (including Git origins) require **Rescan**. The cache is local plain-text data, so do not put secrets in dashboard links.