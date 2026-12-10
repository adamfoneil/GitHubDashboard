using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace GitHubDashboard.Core;

public sealed record DiscoveredRepository(string Name, string Folder, RepositoryMetadata? Metadata,
    string? OriginOwner, string? Error, string? OriginWarning,
    DateTimeOffset? LatestCommitAt = null, string? CommitWarning = null);

public sealed record DashboardSnapshot(string BaseFolder, string DefaultOwner,
    DateTimeOffset ScannedAt, DiscoveredRepository[] Repositories);

public sealed record DashboardLink(string Text, LinkType Type, Uri? Uri, string? Error);

public sealed class DashboardService
{
    public const string MetadataFileName = "github-dashboard.json";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static DashboardSnapshot Scan(string baseFolder, string defaultOwner)
    {
        var root = Path.GetFullPath(baseFolder);
        var repositories = new List<DiscoveredRepository>();
        // Enumerating the root must succeed before replacing the previous snapshot.
        var folders = Directory.GetDirectories(root);
        foreach (var folder in folders.OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var metadata = LoadMetadata(folder);
                if (metadata is null) continue;
                var (owner, warning) = ReadOriginOwner(folder);
                var (commitAt, commitWarning) = ReadLatestCommit(folder);
                repositories.Add(new(Path.GetFileName(folder), folder, metadata, owner, null, warning, commitAt, commitWarning));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                repositories.Add(new(Path.GetFileName(folder), folder, null, null,
                    $"Cannot read {MetadataFileName}: {ex.Message}", null));
            }
        }
        return new(root, defaultOwner.Trim(), DateTimeOffset.Now, repositories.ToArray());
    }

    public static string? OwnerWarning(DiscoveredRepository repository, string defaultOwner)
    {
        if (repository.Metadata is null) return null;
        var usesDefault = string.IsNullOrWhiteSpace(repository.Metadata.Owner);
        var owner = usesDefault ? defaultOwner.Trim() : repository.Metadata.Owner!.Trim();
        if (!IsOwner(owner)) return "Set a valid GitHub owner in the dashboard or Default owner. Internal links are unavailable.";
        if (!usesDefault) return null;
        if (repository.OriginOwner is { } origin && !string.Equals(origin, owner, StringComparison.OrdinalIgnoreCase))
            return $"Default owner '{owner}' differs from GitHub origin owner '{origin}'. Set Owner in this repo's dashboard if needed.";
        if (repository.OriginOwner is null)
            return $"Default owner '{owner}' could not be verified against a local GitHub origin. {repository.OriginWarning}";
        return null;
    }

    public static DashboardLink[] GetLinks(DiscoveredRepository repository, string defaultOwner)
    {
        if (repository.Metadata is not { } metadata) return [];
        var owner = string.IsNullOrWhiteSpace(metadata.Owner) ? defaultOwner.Trim() : metadata.Owner.Trim();
        return metadata.InternalLinks.Select(link => Resolve(link, owner, repository.Name, true))
            .Concat(metadata.ExternalLinks.Select(link => Resolve(link, owner, repository.Name, false))).ToArray();
    }

    public static Uri? GetRepositoryUri(DiscoveredRepository repository, string defaultOwner)
    {
        if (repository.Metadata is not { } metadata) return null;
        var owner = string.IsNullOrWhiteSpace(metadata.Owner) ? defaultOwner.Trim() : metadata.Owner.Trim();
        return IsOwner(owner)
            ? new Uri($"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository.Name)}")
            : null;
    }

    private static DashboardLink Resolve(Link? link, string owner, string name, bool internalLink)
    {
        if (link is null) return new("Invalid link", LinkType.Unspecified, null, "Links cannot be null.");
        var text = string.IsNullOrWhiteSpace(link.Text) ? link.Href : link.Text;
        DashboardLink Invalid(string error) => new(text ?? "Invalid link", link.LinkType, null, error);
        if (string.IsNullOrWhiteSpace(link.Href)) return Invalid("The link is missing Href.");
        if (!internalLink)
        {
            if (Uri.TryCreate(link.Href, UriKind.Absolute, out var external) &&
                (external.Scheme == Uri.UriSchemeHttps || external.Scheme == Uri.UriSchemeHttp) &&
                !string.IsNullOrEmpty(external.Host) && string.IsNullOrEmpty(external.UserInfo))
                return new(text, link.LinkType, external, null);
            return Invalid("External links must be absolute HTTP or HTTPS URLs without credentials.");
        }
        if (!IsOwner(owner)) return Invalid("A valid GitHub owner is required.");
        var href = link.Href.Trim();
        if (href.StartsWith('/') || href.Contains('\\') || Uri.TryCreate(href, UriKind.Absolute, out _))
            return Invalid("Internal links must be relative repository paths, such as actions or issues.");
        var prefix = $"https://github.com/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(name)}/";
        if (!Uri.TryCreate(new Uri(prefix), href, out var uri) ||
            !uri.AbsoluteUri.StartsWith(prefix, StringComparison.Ordinal) ||
            Uri.UnescapeDataString(uri.AbsolutePath).Split('/').Any(segment => segment is "." or ".."))
            return Invalid("Internal links must stay inside this repository.");
        return new(text, link.LinkType, uri, null);
    }

    public static bool IsOwner(string owner) => Regex.IsMatch(owner, @"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?$");

    private static (DateTimeOffset? CommitAt, string? Warning) ReadLatestCommit(string folder)
    {
        var gitPath = Path.Combine(folder, ".git");
        if (!Directory.Exists(gitPath) && !File.Exists(gitPath))
            return (null, "No Git repository was found in this folder.");

        try
        {
            var start = new ProcessStartInfo("git")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in new[] { "-C", folder, "-c", "core.fsmonitor=false", "log", "-1", "--format=%cI", "HEAD" })
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Git did not start.");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10000))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                return (null, "Git timed out while reading the latest commit.");
            }
            if (process.ExitCode != 0)
                return (null, $"Could not read the latest commit: {error.GetAwaiter().GetResult().Trim()}");
            if (!DateTimeOffset.TryParse(output.GetAwaiter().GetResult().Trim(), CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var commitAt))
                return (null, "Git returned an invalid latest commit date.");
            return (commitAt, null);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return (null, $"Could not read the latest commit: {ex.Message}");
        }
    }

    private static (string? Owner, string? Warning) ReadOriginOwner(string folder)
    {
        try
        {
            var git = Path.Combine(folder, ".git");
            if (File.Exists(git))
            {
                var pointer = File.ReadAllText(git).Trim();
                if (!pointer.StartsWith("gitdir:", StringComparison.OrdinalIgnoreCase))
                    return (null, "The .git pointer is invalid.");
                git = Path.GetFullPath(Path.Combine(folder, pointer[7..].Trim()));
            }
            var commonDir = Path.Combine(git, "commondir");
            if (File.Exists(commonDir)) git = Path.GetFullPath(Path.Combine(git, File.ReadAllText(commonDir).Trim()));
            var config = File.ReadAllText(Path.Combine(git, "config"));
            var remote = Regex.Match(config, "(?ms)^\\s*\\[remote\\s+\"origin\"\\]\\s*$(?<body>.*?)(?=^\\s*\\[|\\z)");
            var url = Regex.Match(remote.Groups["body"].Value, @"(?m)^\s*url\s*=\s*(.+?)\s*$").Groups[1].Value.Trim('"');
            var scp = Regex.Match(url, @"^(?:git@)?github\.com:([^/]+)/[^/]+/?$", RegexOptions.IgnoreCase);
            if (scp.Success) return (scp.Groups[1].Value, null);
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
            {
                var parts = uri.AbsolutePath.Trim('/').Split('/');
                if (parts.Length == 2) return (Uri.UnescapeDataString(parts[0]), null);
            }
            return (null, "No supported GitHub origin was found.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return (null, $"Could not read Git origin: {ex.Message}");
        }
    }

    public static DashboardSnapshot? Load(string path)
    {
        try
        {
            var snapshot = JsonSerializer.Deserialize<DashboardSnapshot>(File.ReadAllText(path), JsonOptions)
                ?? throw new JsonException("The cache is empty.");
            if (string.IsNullOrWhiteSpace(snapshot.BaseFolder) || snapshot.DefaultOwner is null ||
                snapshot.Repositories is null || snapshot.Repositories.Any(repo => repo is null ||
                    string.IsNullOrWhiteSpace(repo.Name) || string.IsNullOrWhiteSpace(repo.Folder) ||
                    (repo.Metadata is { } metadata && (metadata.InternalLinks is null || metadata.ExternalLinks is null))))
                throw new JsonException("The cache has invalid repository data. Rescan to rebuild it.");
            return snapshot;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    public static RepositoryMetadata? LoadMetadata(string folder)
    {
        string json;
        // Do not use File.Exists: access failures must be reported, not treated as new files.
        try { json = File.ReadAllText(Path.Combine(folder, MetadataFileName)); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        var metadata = JsonSerializer.Deserialize<RepositoryMetadata>(json, JsonOptions)
            ?? throw new JsonException("The dashboard must be a JSON object.");
        if (metadata.InternalLinks is null || metadata.ExternalLinks is null)
            throw new JsonException("Link arrays cannot be null; use [] instead.");
        return metadata;
    }

    public static void SaveMetadata(string folder, RepositoryMetadata metadata) =>
        WriteJson(Path.Combine(folder, MetadataFileName), metadata);

    public static void Save(string path, DashboardSnapshot snapshot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        WriteJson(path, snapshot);
    }

    private static void WriteJson<T>(string path, T value)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(value, JsonOptions));
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
