using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GitHubDashboard.Core;
using Microsoft.Win32;

namespace GitHubDashboard.App;

public partial class MainWindow : Window
{
    private readonly string cachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GitHubDashboard", "discoveries.json");
    private readonly FileIconService fileIconService = new();
    private DashboardSnapshot? snapshot;
    private bool busy;

    public MainWindow() => InitializeComponent();

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        try
        {
            snapshot = await Task.Run(() => DashboardService.Load(cachePath));
            if (snapshot is not null)
            {
                BaseFolderBox.Text = snapshot.BaseFolder;
                OwnerBox.Text = snapshot.DefaultOwner;
                Render();
            }
            else StatusText.Text = "Choose a base folder to discover repository dashboards.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ReportError("Could not load cached discoveries. Choose a folder to rebuild the cache.", ex);
        }
        finally { SetBusy(false); }
    }

    private async void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var dialog = new OpenFolderDialog { Title = "Choose the folder containing your repositories", Multiselect = false };
        if (Directory.Exists(BaseFolderBox.Text)) dialog.InitialDirectory = BaseFolderBox.Text;
        if (dialog.ShowDialog(this) == true) await ScanAsync(dialog.FolderName);
    }

    private async void Rescan_Click(object sender, RoutedEventArgs e)
    {
        if (!busy && !string.IsNullOrWhiteSpace(BaseFolderBox.Text)) await ScanAsync(BaseFolderBox.Text);
    }

    private async void EditDashboards_Click(object sender, RoutedEventArgs e)
    {
        if (busy || string.IsNullOrWhiteSpace(BaseFolderBox.Text)) return;
        var editor = new MetadataEditorWindow(BaseFolderBox.Text, OwnerBox.Text) { Owner = this };
        editor.ShowDialog();
        if (editor.HasSavedChanges) await ScanAsync(BaseFolderBox.Text);
    }

    private async Task ScanAsync(string folder)
    {
        SetBusy(true);
        StatusText.Text = "Scanning immediate repository folders...";
        var owner = OwnerBox.Text;
        try
        {
            snapshot = await Task.Run(() => DashboardService.Scan(folder, owner));
            BaseFolderBox.Text = snapshot.BaseFolder;
            Render();
            await SaveAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportError("Scan failed. Previous discoveries have been kept.", ex);
        }
        finally { SetBusy(false); }
    }

    private async void ApplyOwner_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        OwnerBox.Text = OwnerBox.Text.Trim();
        if (snapshot is null)
        {
            StatusText.Text = "Choose a base folder to save this default owner with your discoveries.";
            return;
        }
        SetBusy(true);
        try
        {
            snapshot = snapshot with { DefaultOwner = OwnerBox.Text };
            Render();
            await SaveAsync();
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
        RepositoryTiles.ItemsSource = snapshot.Repositories.Select(repo => new RepositoryTile(
            repo.Name, repo.Folder,
            repo.Error ?? DashboardService.OwnerWarning(repo, snapshot.DefaultOwner) ?? "",
            string.IsNullOrWhiteSpace(repo.Metadata?.IDECommand) ? null : repo.Metadata.IDECommand.Trim(),
            fileIconService.GetIcon(repo.Metadata?.IDECommand),
            DashboardService.GetLinks(repo, snapshot.DefaultOwner)
                .GroupBy(link => link.Type).OrderBy(group => group.Key)
                .Select(group => new LinkGroup(group.Key == LinkType.Unspecified ? "Links" : group.Key.ToString(),
                    group.Select(link => new LinkTile(link.Text, link.Uri, link.Error ?? link.Uri?.AbsoluteUri ?? "", link.Type)).ToArray()))
                .ToArray())).ToArray();
        var errors = snapshot.Repositories.Count(repo => repo.Error is not null);
        StatusText.Text = $"{snapshot.Repositories.Length} dashboard(s). Last scan: {snapshot.ScannedAt:g}. " +
            (errors > 0 ? $"{errors} dashboard(s) could not be read. " : "") +
            "Showing cached discoveries; Rescan refreshes files and Git origins.";
        if (snapshot.Repositories.Length == 0)
            StatusText.Text += $" No {DashboardService.MetadataFileName} files found in immediate child folders.";
    }

    private void Link_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Uri uri }) return;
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
        SettingsPanel.IsEnabled = !value;
        OwnerPanel.IsEnabled = !value;
        RescanButton.IsEnabled = !value && !string.IsNullOrWhiteSpace(BaseFolderBox.Text);
        EditDashboardsButton.IsEnabled = !value && !string.IsNullOrWhiteSpace(BaseFolderBox.Text);
    }

    private void ReportError(string message, Exception ex)
    {
        StatusText.Text = $"{message} {ex.Message}";
        MessageBox.Show(this, StatusText.Text, "GitHub Dashboard", MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}

public sealed record RepositoryTile(string Name, string Folder, string Warning, string? IdeCommand,
    ImageSource? IdeIcon, LinkGroup[] Groups);
public sealed record LinkGroup(string Name, LinkTile[] Links)
{
    public bool IsGitHub => Links.Length > 0 && Links.All(link => link.IsGitHub);
}
public sealed record LinkTile(string Text, Uri? Uri, string Tooltip, LinkType Type)
{
    public bool IsEnabled => Uri is not null;
    public bool IsGitHub => Uri is not null &&
        (string.Equals(Uri.Host, "github.com", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(Uri.Host, "www.github.com", StringComparison.OrdinalIgnoreCase));
    public bool IsNuGet => !IsGitHub && (Type == LinkType.NuGet || (Uri is not null &&
        (string.Equals(Uri.Host, "nuget.org", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(Uri.Host, "www.nuget.org", StringComparison.OrdinalIgnoreCase))));
}
