namespace GitHubDashboard.Core;

public enum LinkType
{
    Unspecified,
    Healthcheck,
    Version,
    /// <summary>
    /// package home page
    /// </summary>
    NuGet,
    /// <summary>
    /// i.e. DigitalOcean dashboard/app manager
    /// </summary>
    Hosting,
    Production,
    Staging,
    Development
}

public record Link(
    string Text,
    string Href,
    LinkType LinkType = LinkType.Unspecified
    );

public record ActionsLink() : Link("Actions", "actions");
public record IssuesLink() : Link("Issues", "issues");
public record PullRequestsLink() : Link("Pull Requests", "pulls");

/// <summary>
/// repo owners would add a json file github-dashboard.json with this model to describe relevant links to show
/// </summary>
public class RepositoryMetadata
{
    /// <summary>
    /// sets the {owner} part of the github.com path
    /// </summary>
    public string? Owner { get; set; }
    /// <summary>
    /// Solution or project path to open with its Windows file association, relative to the repository or absolute.
    /// Leave blank to hide the IDE button.
    /// </summary>
    public string? IDECommand { get; set; }
    /// <summary>
    /// assumes https://github.com/{owner}/{repo} prefix -- intended for commonly-used pages (workflows, issues, PRs, etc.) that are part of the repo itself
    /// </summary>
    public Link[] InternalLinks { get; set; } = [];
    /// <summary>
    /// product or admin pages, NuGet packages, etc. -- intended for links that are not part of the repo itself
    /// </summary>
    public Link[] ExternalLinks { get; set; } = [];
}
