namespace GitHubDashboard.Core;


public record RepositoryInfo(
    string Name,
    string Owner,
    // looks for a dashboard-meta.json file in the root of the repo and parses it into this model
    RepositoryMetadata Metadata
    );
