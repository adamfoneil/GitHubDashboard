namespace GitHubDashboard.Core;


public record RepositoryInfo(
    string Name,
    string Owner,
    // Metadata from github-dashboard.json in the repository root.
    RepositoryMetadata Metadata
    );
