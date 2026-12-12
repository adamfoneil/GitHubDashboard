using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using GitHubDashboard.Core;

namespace GitHubDashboard.App;

public partial class MainWindow : Window
{
    private readonly string cachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GitHubDashboard", "discoveries.json");
    private readonly string windowStatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GitHubDashboard", "windowstate.json");
    private readonly VisibilityPreferences visibility = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GitHubDashboard", "visibility.json"));
    private readonly FileIconService fileIconService = new();
    private readonly DispatcherTimer ageTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private DashboardSnapshot? snapshot;
    private bool busy;

    public MainWindow()
    {
        InitializeComponent();
        ageTimer.Tick += (_, _) =>
        {
            if (RepositoryTiles.ItemsSource is IEnumerable<RepositoryTile> tiles)
                foreach (var tile in tiles) tile.RefreshCommitAge();
        };
        ageTimer.Start();
        Closed += (_, _) => ageTimer.Stop();
        Closing += (_, _) => SaveWindowState();
        RestoreWindowState();
    }

    private void RestoreWindowState()
    {
        var state = WindowStateData.Load(windowStatePath);
        if (state is not null)
        {
            Left = state.Left;
            Top = state.Top;
            Width = state.Width;
            Height = state.Height;
            base.WindowState = state.State;
        }
    }

    private void SaveWindowState()
    {
        var state = new WindowStateData(Left, Top, Width, Height, base.WindowState);
        state.Save(windowStatePath);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            snapshot = await Task.Run(() => DashboardService.Load(cachePath));
            if (snapshot is not null) Render();
            else StatusText.Text = "Configure a base folder and default owner to discover repository dashboards.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ReportError("Could not load cached discoveries. Choose a folder to rebuild the cache.", ex);
        }
        finally { SetBusy(false); }
        if (!HasConfiguredSettings) ShowSettings();
    }

    private bool HasConfiguredSettings => snapshot is not null &&
        Directory.Exists(snapshot.BaseFolder) && DashboardService.IsOwner(snapshot.DefaultOwner.Trim());

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (!busy) ShowSettings();
    }

    private void ShowSettings()
    {
        var dialog = new SettingsWindow(snapshot?.BaseFolder ?? "", snapshot?.DefaultOwner ?? "", ApplySettingsAsync)
        {
            Owner = this
        };
        dialog.ShowDialog();
        if (!HasConfiguredSettings)
            StatusText.Text = "A base folder and valid default owner are required. Use Edit settings to configure them.";
        SetBusy(false);
    }

    private async Task<bool> ApplySettingsAsync(string folder, string owner)
    {
        SetBusy(true);
        StatusText.Text = "Saving settings...";
        try
        {
            var current = snapshot;
            var updated = current is not null && string.Equals(current.BaseFolder, folder, StringComparison.OrdinalIgnoreCase)
                ? current with { DefaultOwner = owner }
                : await Task.Run(() => DashboardService.Scan(folder, owner));
            await Task.Run(() => DashboardService.Save(cachePath, updated));
            snapshot = updated;
            Render();
            return true;
        }
        finally { SetBusy(false); }
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        if (!busy && HasConfiguredSettings) await ScanAsync(snapshot!.BaseFolder);
    }

    private async void EditDashboards_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !HasConfiguredSettings) return;
        await EditDashboardAsync(null);
    }

    private async void EditRepository_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !HasConfiguredSettings || sender is not Hyperlink { DataContext: RepositoryTile tile }) return;
        await EditDashboardAsync(tile.Folder);
    }

    private void HideRepository_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !HasConfiguredSettings || sender is not Hyperlink { DataContext: RepositoryTile tile } ||
            !File.Exists(Path.Combine(tile.Folder, DashboardService.MetadataFileName))) return;
        try
        {
            visibility.SetVisible(tile.Folder, false);
            Render();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportError("Could not save tile visibility.", ex);
        }
    }

    private async Task EditDashboardAsync(string? selectedFolderPath)
    {
        var current = snapshot!;
        var editor = new MetadataEditorWindow(current.BaseFolder, current.DefaultOwner, visibility, selectedFolderPath) { Owner = this };
        editor.ShowDialog();
        if (editor.HasVisibilityChanges) Render();
        if (editor.HasSavedChanges) await ScanAsync(current.BaseFolder);
    }

    private async Task ScanAsync(string folder)
    {
        SetBusy(true);
        StatusText.Text = "Scanning immediate repository folders...";
        var owner = snapshot!.DefaultOwner;
        try
        {
            snapshot = await Task.Run(() => DashboardService.Scan(folder, owner));
            Render();
            await SaveAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportError("Scan failed. Previous discoveries have been kept.", ex);
        }
        finally { SetBusy(false); }
    }

    private async Task SaveAsync()
    {
        var current = snapshot!;
        try { await Task.Run(() => DashboardService.Save(cachePath, current)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportError("Discoveries are displayed, but could not be saved for next time.", ex);
        }
    }

    private void Render()
    {
        if (snapshot is null) return;
        SettingsText.Text = $"Base folder: {snapshot.BaseFolder} | Default owner: " +
            (string.IsNullOrWhiteSpace(snapshot.DefaultOwner) ? "Not configured" : snapshot.DefaultOwner);
        var faviconService = new FaviconService();
        var tiles = snapshot.Repositories.Where(repo => visibility.IsVisible(repo.Folder)).Select(repo => new RepositoryTile(
            repo.Name, repo.Folder, DashboardService.GetRepositoryUri(repo, snapshot.DefaultOwner),
            repo.LatestCommitAt, repo.CommitWarning,
            repo.Error ?? DashboardService.OwnerWarning(repo, snapshot.DefaultOwner) ?? "",
            string.IsNullOrWhiteSpace(repo.Metadata?.IDECommand) ? null : repo.Metadata.IDECommand.Trim(),
            fileIconService.GetIcon(repo.Metadata?.IDECommand),
            DashboardService.GetLinks(repo, snapshot.DefaultOwner)
                .GroupBy(link => link.Type).OrderBy(group => group.Key)
                .Select(group => new LinkGroup(group.Key == LinkType.Unspecified ? "Links" : group.Key.ToString(),
                    group.Select(link => new LinkTile(link.Text, link.Uri, link.Error ?? link.Uri?.AbsoluteUri ?? "", link.Type)).ToArray()))
                .ToArray())).ToArray();
        RepositoryTiles.ItemsSource = tiles;
        RepositoryCountText.Text = $"{tiles.Length} Repositories";
        foreach (var link in tiles.SelectMany(tile => tile.Groups).SelectMany(group => group.Links))
            if (link.Type == LinkType.Production && link.Uri is not null)
                _ = link.LoadFaviconAsync(faviconService);
        var errors = snapshot.Repositories.Count(repo => repo.Error is not null);
        StatusText.Text = $"Last scan: {snapshot.ScannedAt:g}. " +
            (errors > 0 ? $"{errors} dashboard(s) could not be read. " : "") +
            "Showing cached discoveries; Rescan refreshes files and Git origins.";
        if (snapshot.Repositories.Length == 0)
            StatusText.Text += $" No {DashboardService.MetadataFileName} files found in immediate child folders.";
    }

    private void Link_Click(object sender, RoutedEventArgs e)
    {
        var uri = sender switch
        {
            Button { Tag: Uri buttonUri } => buttonUri,
            Hyperlink { Tag: Uri hyperlinkUri } => hyperlinkUri,
            _ => null
        };
        if (uri is null) return;
        try { Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ReportError("Could not open the link in your browser.", ex);
        }
    }

    private void OpenIde_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: RepositoryTile { IdeCommand: { } command } tile }) return;
        try
        {
            var path = Path.GetFullPath(command, tile.Folder);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = tile.Folder });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or
                                   UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportError("Could not open the IDE path.", ex);
        }
    }

    private void SetBusy(bool value)
    {
        busy = value;
        SettingsLink.IsEnabled = !value;
        var ready = !value && HasConfiguredSettings;
        RepositoryTiles.IsEnabled = ready;
        RescanButton.IsEnabled = ready;
        EditDashboardsButton.IsEnabled = ready;
    }

    private void ReportError(string message, Exception ex)
    {
        StatusText.Text = $"{message} {ex.Message}";
        MessageBox.Show(this, StatusText.Text, "GitHub Dashboard", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}

public sealed record RepositoryTile(string Name, string Folder, Uri? RepositoryUri,
    DateTimeOffset? LatestCommitAt, string? CommitWarning, string Warning, string? IdeCommand,
    ImageSource? IdeIcon, LinkGroup[] Groups) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool HasRepositoryUri => RepositoryUri is not null;
    public string RepositoryTooltip => RepositoryUri?.AbsoluteUri ?? "A valid GitHub owner and readable dashboard are required.";
    public string CommitDate => LatestCommitAt is { } date ? date.ToLocalTime().ToString("g") : "Commit unavailable";
    public string CommitTooltip => LatestCommitAt is { } date
        ? $"Local HEAD commit: {date.ToLocalTime():F}"
        : CommitWarning ?? "Commit date not cached. Rescan to read it.";
    public string CommitAge => LatestCommitAt is { } date ? FormatAge(date, DateTimeOffset.Now) : "";

    public void RefreshCommitAge() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CommitAge)));

    private static string FormatAge(DateTimeOffset date, DateTimeOffset now)
    {
        var span = now - date;
        var future = span < TimeSpan.Zero;
        var seconds = Math.Abs(span.TotalSeconds);
        if (seconds < 60) return "just now";
        var (count, unit) = seconds switch
        {
            < 3600 => ((int)(seconds / 60), "minute"),
            < 86400 => ((int)(seconds / 3600), "hour"),
            < 2592000 => ((int)(seconds / 86400), "day"),
            < 31536000 => ((int)(seconds / 2592000), "month"),
            _ => ((int)(seconds / 31536000), "year")
        };
        var age = $"{count} {unit}{(count == 1 ? "" : "s")}";
        return future ? $"in {age}" : $"{age} ago";
    }
}
public sealed record LinkGroup(string Name, LinkTile[] Links)
{
    public bool IsGitHub => Links.Length > 0 && Links.All(link => link.IsGitHub);
    public bool IsNuGet => Links.Length > 0 && Links.All(link => link.Type == LinkType.NuGet);
}
public sealed record LinkTile(string Text, Uri? Uri, string Tooltip, LinkType Type) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public ImageSource? Favicon { get; private set; }
    public string? FaviconMessage { get; private set; }
    public string DisplayTooltip => FaviconMessage is null ? Tooltip : $"{Tooltip}\n{FaviconMessage}";
    public bool IsEnabled => Uri is not null;
    public bool IsGitHub => Uri is not null &&
        (string.Equals(Uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(Uri.Host, "www.github.com", StringComparison.OrdinalIgnoreCase));

    public override string ToString()
    {
        return $"LinkTile {{ Text = {Text}, Uri = {Uri}, Tooltip = {Tooltip}, Type = {Type}, FaviconMessage = {FaviconMessage} }}";
    }

    internal async Task LoadFaviconAsync(FaviconService service)
    {
        if (Uri is null) return;
        var result = await service.GetAsync(Uri);
        Favicon = result.Image;
        FaviconMessage = result.Message;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Favicon)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayTooltip)));
    }
}
