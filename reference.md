# GitHub Dashboard Technical Reference

## Run

Requires Windows and the .NET 11 SDK. Open `GitHubDashboard.slnx` in Visual Studio and set `GitHubDashboard.App` as the startup project, or run:

```powershell
dotnet run --project .\GitHubDashboard.App\GitHubDashboard.App.csproj
```

The app follows the Windows light or dark app theme, including changes made while it is running.

On first startup, the **Settings** dialog opens automatically. Choose an existing base folder containing your repository folders and enter a valid **Default owner**, then click **Save**. Both settings are required; cancelling leaves dashboard actions disabled until you configure them. The bottom status bar displays the current values; click **Edit settings...** to reopen the same dialog. Startup also prompts when cached settings are incomplete, the owner is invalid, or the base folder no longer exists. Failed scans or saves leave the dialog open and preserve the previous settings.

Only immediate child folders are inspected; the base folder itself and deeper descendants are not scanned. Folders without a dashboard file are omitted. Invalid or unreadable dashboard files appear as tiles with an error rather than stopping other discoveries.

A nonblank `RepositoryMetadata.Owner` always takes precedence. Each repository title links to `https://github.com/{owner}/{folder-name}` in your default browser, using the same owner rules as internal links. The title is disabled if the dashboard cannot be read or the owner is invalid. Links are grouped by `LinkType`, appear beside their group heading and wrap as needed, and open in your default browser; invalid links are disabled with an explanation in their tooltip. GitHub and NuGet destinations have icons, as do links marked with the NuGet type. Production link buttons asynchronously load a supported favicon from the destination page or its `/favicon.ico`; if none is available, the button remains usable without an icon and its tooltip explains why. Loading these icons makes HTTP requests to the configured site and its advertised icon URLs, even when showing cached discoveries.

Opposite the title, the tile shows the local checkout's latest `HEAD` commit date in local time and its relative age, refreshed each minute. This is the commit's committer date, not a live GitHub query; other branches and unfetched remote commits are not included. Git must be available on PATH when scanning. If the commit cannot be read (including an empty repository), the tile shows `Commit unavailable` with details in its tooltip.

## Repository configuration

Click **Edit dashboards...** after choosing a base folder to create or edit `github-dashboard.json`. The editor lists every immediate child folder, including folders without an existing dashboard. Select a folder, edit **Owner** and **IDECommand**, and add, edit or delete rows in the **InternalLinks** and **ExternalLinks** grids. Each row has Text, Href and LinkType fields; select a row and press Delete to remove it. The **Actions**, **Issues** and **Pull Requests** checkboxes add their preset internal links without duplicating an existing path; unchecking removes links with that preset path.

Click **Hide** on a tile to remove it from the dashboard. In the editor, use the checkbox beside a folder to hide or show its tile; folders without a dashboard file cannot be toggled until one is saved. Visibility changes take effect independently of dashboard edits and are saved per Windows user in `%LOCALAPPDATA%\GitHubDashboard\visibility.json`, keyed by folder path. They do not change the repository's dashboard file and persist across rescans.

Click **Save** to write the selected folder's file. Switching folders or closing prompts to save or discard unsaved edits. Unreadable or malformed files are reported and are not overwritten by the editor; repair them on disk and reopen the editor. The main dashboard rescans automatically when you close the editor after saving.

For a repository folder named `my-repo`:

```json
{
  "Owner": "my-organization",
  "IDECommand": "my-repo.slnx",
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

Omit `Owner` (or use null/blank) to use the app's default owner. Property names are case-insensitive. `LinkType` accepts `Unspecified`, `Healthcheck`, `Version`, `NuGet`, `Hosting`, `Production`, `Staging` or `Development`; numeric enum values are also accepted. Omitted link arrays default to empty; use `[]`, not null. Internal `Href` values must be relative paths inside the repository and resolve to `https://github.com/{owner}/{folder-name}/{Href}`. External links must be absolute HTTP/HTTPS URLs without credentials.

A nonblank `IDECommand` adds an icon-only **Open in IDE** button beside the repository path. Supply a solution or project path relative to the repository folder, or an absolute path; it is not a command line and does not accept arguments. Windows opens the path using its configured file association, and the button shows the associated file-type icon when available, or a generic icon otherwise. Missing files or associations are reported when opening. Leave `IDECommand` blank or omit it to hide the button. Only configure paths you trust: opening a file can launch its associated application.

### Default-owner warnings

When a default owner is used, the app compares it with the local GitHub `origin` in `.git/config` (including worktree pointers). A mismatch shows a warning with the origin owner; the app does not silently override your choice. Set `Owner` in that repository's JSON, or change the default in **Edit settings...** and click **Save**. Missing/invalid owners disable internal links. Missing or unsupported origins show an unverified-owner warning.

This check is local and offline: it does not confirm that the GitHub repository exists or that you can access it. A renamed/deleted/private repository may still produce a GitHub 404 in your browser. External links remain usable regardless of the owner.

## Cache and rescanning

Discoveries, parsed metadata, origin information, commit dates, base folder and default owner are saved to `%LOCALAPPDATA%\GitHubDashboard\discoveries.json`. Startup loads this snapshot without scanning repositories. **Rescan** refreshes the selected base folder and replaces the cached discoveries, removing tiles for deleted dashboard files. Saving settings with a new folder scans it immediately. Changing only the default owner updates cached tiles without rescanning. Older caches do not contain commit dates; rescan to populate them.

Unreadable caches and failed writes are reported explicitly. A failed root scan preserves the previous discoveries; individual repository errors are shown on their tiles. Changes on disk (including Git origins and commits) require **Rescan**. The cache is local plain-text data, so do not put secrets in dashboard links.
