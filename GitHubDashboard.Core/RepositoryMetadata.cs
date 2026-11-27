namespace GitHubDashboard.Core;

public record Link(
    string Text,
    string Href
    );

/// <summary>
/// repo owners would add a json file dashboard-meta.json with this model to describe relevant links to show
/// </summary>
public class RepositoryMetadata
{
    public string? HealthCheckEndpoint { get; set; }
    /// <summary>
    /// assumes https://github.com/{owner}/{repo} prefix -- intended for commonly-used workflows
    /// </summary>
    public Link[] InternalLinks { get; set; } = [];
    /// <summary>
    /// product or admin pages
    /// </summary>
    public Link[] ExternalLinks { get; set; } = [];
}
