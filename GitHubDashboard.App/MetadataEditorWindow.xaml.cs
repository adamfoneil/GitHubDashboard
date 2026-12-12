using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using GitHubDashboard.Core;

namespace GitHubDashboard.App;

public partial class MetadataEditorWindow : Window, INotifyPropertyChanged
{
    private readonly string baseFolder;
    private readonly string defaultOwner;
    private readonly VisibilityPreferences visibility;
    private readonly string? selectedFolderPath;
    private readonly HashSet<EditableLink> observedLinks = [];
    private EditorFolder? selectedFolder;
    private string? originalMetadata;
    private bool changingSelection;
    private EditorFolder[] allFolders = [];

    public ObservableCollection<EditableLink> InternalLinks { get; } = [];
    public ObservableCollection<EditableLink> ExternalLinks { get; } = [];
    public bool HasSavedChanges { get; private set; }
    public bool HasVisibilityChanges { get; private set; }
    public bool HasActions { get => HasPreset(new ActionsLink()); set => SetPreset(new ActionsLink(), value); }
    public bool HasIssues { get => HasPreset(new IssuesLink()); set => SetPreset(new IssuesLink(), value); }
    public bool HasPullRequests { get => HasPreset(new PullRequestsLink()); set => SetPreset(new PullRequestsLink(), value); }
    public event PropertyChangedEventHandler? PropertyChanged;

    public MetadataEditorWindow(string baseFolder, string defaultOwner, VisibilityPreferences visibility, string? selectedFolderPath = null)
    {
        this.baseFolder = baseFolder;
        this.defaultOwner = defaultOwner;
        this.visibility = visibility;
        this.selectedFolderPath = selectedFolderPath;
        InitializeComponent();
        DataContext = this;
        BaseFolderText.Text = baseFolder;
        InternalTypeColumn.ItemsSource = Enum.GetValues<LinkType>();
        ExternalTypeColumn.ItemsSource = Enum.GetValues<LinkType>();
        InternalLinks.CollectionChanged += (_, _) =>
        {
            foreach (var link in observedLinks.Where(link => !InternalLinks.Contains(link)).ToArray())
            {
                link.PropertyChanged -= InternalLinkChanged;
                observedLinks.Remove(link);
            }
            foreach (var link in InternalLinks)
                if (observedLinks.Add(link)) link.PropertyChanged += InternalLinkChanged;
            NotifyPresets();
        };
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            allFolders = Directory.GetDirectories(baseFolder)
                .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Select(folder => new EditorFolder(Path.GetFileName(folder), folder, visibility)).ToArray();
            var initialFolder = selectedFolderPath is null ? null : allFolders.FirstOrDefault(folder =>
                string.Equals(folder.Path, selectedFolderPath, StringComparison.OrdinalIgnoreCase));
            ApplyFolderFilter(initialFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ReportError("Could not list repository folders.", ex);
        }
    }

    private static bool HasDashboard(EditorFolder folder) => folder.HasDashboard;

    private void Visibility_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: EditorFolder folder } checkBox) return;
        try
        {
            if (folder.HasDashboard)
            {
                visibility.SetVisible(folder.Path, checkBox.IsChecked == true);
                HasVisibilityChanges = true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ReportError("Could not save tile visibility.", ex);
        }
        folder.RefreshVisibility();
    }

    private void ApplyFolderFilter(EditorFolder? keep)
    {
        var folders = FolderFilter.SelectedIndex switch
        {
            1 => allFolders.Where(HasDashboard).ToArray(),
            2 => allFolders.Where(folder => !HasDashboard(folder)).ToArray(),
            _ => allFolders
        };
        FolderList.ItemsSource = folders;
        FolderList.SelectedItem = keep is not null && folders.Contains(keep) ? keep : folders.FirstOrDefault();
        if (folders.Length == 0)
            StatusText.Text = allFolders.Length == 0 ? "The base folder has no immediate child folders." : "No folders match this filter.";
    }

    private void FolderFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || changingSelection || e.OriginalSource != FolderFilter) return;
        if (!ConfirmPendingChanges())
        {
            changingSelection = true;
            try { FolderFilter.SelectedItem = e.RemovedItems.Count > 0 ? e.RemovedItems[0] : FolderFilter.SelectedItem; }
            finally { changingSelection = false; }
            return;
        }
        var keep = selectedFolder;
        // Pending changes were already resolved, so the selection change must not prompt again.
        originalMetadata = null;
        selectedFolder = null;
        ApplyFolderFilter(keep);
    }

    private void FolderList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (changingSelection) return;
        var next = FolderList.SelectedItem as EditorFolder;
        if (!ConfirmPendingChanges())
        {
            changingSelection = true;
            try { FolderList.SelectedItem = selectedFolder; }
            finally { changingSelection = false; }
            return;
        }
        selectedFolder = next;
        originalMetadata = null;
        EditorPanel.IsEnabled = SaveButton.IsEnabled = false;
        InternalLinks.Clear();
        ExternalLinks.Clear();
        MetadataOwnerBox.Text = IDECommandBox.Text = "";
        FileText.Text = "";
        if (next is null) return;
        FileText.Text = Path.Combine(next.Path, DashboardService.MetadataFileName);
        try
        {
            var existing = DashboardService.LoadMetadata(next.Path);
            var metadata = existing ?? new RepositoryMetadata();
            if (metadata.InternalLinks.Any(link => link is null) || metadata.ExternalLinks.Any(link => link is null))
                throw new JsonException("Links cannot be null.");
            MetadataOwnerBox.Text = metadata.Owner ?? "";
            IDECommandBox.Text = metadata.IDECommand ?? "";
            foreach (var link in metadata.InternalLinks) InternalLinks.Add(new EditableLink(link));
            foreach (var link in metadata.ExternalLinks) ExternalLinks.Add(new EditableLink(link));
            originalMetadata = Fingerprint();
            EditorPanel.IsEnabled = SaveButton.IsEnabled = true;
            StatusText.Text = existing is null ? "New dashboard. Click Save to create the file." : "Dashboard loaded.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ReportError("Could not load this dashboard. Repair the file on disk and reopen the editor; it will not be overwritten.", ex);
        }
    }

    private RepositoryMetadata GetMetadata() => new()
    {
        Owner = string.IsNullOrWhiteSpace(MetadataOwnerBox.Text) ? null : MetadataOwnerBox.Text,
        IDECommand = string.IsNullOrWhiteSpace(IDECommandBox.Text) ? null : IDECommandBox.Text,
        InternalLinks = InternalLinks.Select(link => link.ToLink()).ToArray(),
        ExternalLinks = ExternalLinks.Select(link => link.ToLink()).ToArray()
    };

    private string Fingerprint() => JsonSerializer.Serialize(GetMetadata());

    private bool CommitEdits()
    {
        foreach (var grid in new[] { InternalLinksGrid, ExternalLinksGrid })
        {
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true))
            {
                StatusText.Text = "Finish editing the link row before continuing.";
                MessageBox.Show(this, StatusText.Text, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }
        return true;
    }

    private bool SaveMetadata()
    {
        if (selectedFolder is null || originalMetadata is null || !CommitEdits()) return false;
        var metadata = GetMetadata();
        var links = metadata.InternalLinks.Concat(metadata.ExternalLinks).ToArray();
        var error = links.Any(link => string.IsNullOrWhiteSpace(link.Href))
            ? "Each link needs an Href. Delete unused rows before saving."
            : links.Any(link => !Enum.IsDefined(link.LinkType)) ? "Choose a supported LinkType for every link." : null;
        // An unset default owner is allowed; validate relative paths independently of that setting.
        var owner = string.IsNullOrWhiteSpace(metadata.Owner) ? defaultOwner.Trim() : metadata.Owner.Trim();
        var repository = new DiscoveredRepository(selectedFolder.Name, selectedFolder.Path, metadata, null, null, null);
        error ??= DashboardService.GetLinks(repository, string.IsNullOrWhiteSpace(owner) ? "owner" : owner)
            .FirstOrDefault(link => link.Error is not null)?.Error;
        if (error is not null)
        {
            StatusText.Text = error;
            MessageBox.Show(this, error, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        try
        {
            DashboardService.SaveMetadata(selectedFolder.Path, metadata);
            selectedFolder.RefreshVisibility();
            originalMetadata = Fingerprint();
            HasSavedChanges = true;
            StatusText.Text = $"Saved {FileText.Text}";
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ReportError("Could not save the dashboard. Your edits have been kept.", ex);
            return false;
        }
    }

    private bool ConfirmPendingChanges()
    {
        if (originalMetadata is null) return true;
        if (!CommitEdits()) return false;
        if (Fingerprint() == originalMetadata) return true;
        var answer = MessageBox.Show(this, $"Save changes to {selectedFolder?.Name} before continuing?",
            Title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        return answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && SaveMetadata());
    }

    private bool HasPreset(Link preset) => InternalLinks.Any(link => MatchesPreset(link, preset));

    private static bool MatchesPreset(EditableLink link, Link preset) =>
        string.Equals(link.Href.Trim(), preset.Href, StringComparison.OrdinalIgnoreCase);

    private void SetPreset(Link preset, bool enabled)
    {
        if (!CommitEdits()) { NotifyPresets(); return; }
        if (enabled)
        {
            if (!HasPreset(preset)) InternalLinks.Add(new EditableLink(preset));
        }
        else
        {
            foreach (var link in InternalLinks.Where(link => MatchesPreset(link, preset)).ToArray()) InternalLinks.Remove(link);
        }
        NotifyPresets();
    }

    private void InternalLinkChanged(object? sender, PropertyChangedEventArgs e) => NotifyPresets();

    private void NotifyPresets()
    {
        PropertyChanged?.Invoke(this, new(nameof(HasActions)));
        PropertyChanged?.Invoke(this, new(nameof(HasIssues)));
        PropertyChanged?.Invoke(this, new(nameof(HasPullRequests)));
    }

    private void Save_Click(object sender, RoutedEventArgs e) => SaveMetadata();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_Closing(object? sender, CancelEventArgs e) => e.Cancel = !ConfirmPendingChanges();

    private void ReportError(string message, Exception ex)
    {
        StatusText.Text = $"{message} {ex.Message}";
        MessageBox.Show(this, StatusText.Text, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
    }
}

public sealed class EditorFolder(string name, string path, VisibilityPreferences visibility) : INotifyPropertyChanged
{
    public string Name { get; } = name;
    public string Path { get; } = path;
    public bool HasDashboard => File.Exists(System.IO.Path.Combine(Path, DashboardService.MetadataFileName));
    public bool IsVisible => visibility.IsVisible(Path);
    public event PropertyChangedEventHandler? PropertyChanged;
    public void RefreshVisibility()
    {
        PropertyChanged?.Invoke(this, new(nameof(IsVisible)));
        PropertyChanged?.Invoke(this, new(nameof(HasDashboard)));
    }
}

public sealed class EditableLink : INotifyPropertyChanged
{
    private string text = "";
    private string href = "";
    private LinkType linkType;

    public EditableLink() { }
    public EditableLink(Link link) { text = link.Text ?? ""; href = link.Href ?? ""; linkType = link.LinkType; }
    public string Text { get => text; set { text = value; Notify(); } }
    public string Href { get => href; set { href = value; Notify(); } }
    public LinkType LinkType { get => linkType; set { linkType = value; Notify(); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    public Link ToLink() => new(Text, Href, LinkType);
    private void Notify([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
