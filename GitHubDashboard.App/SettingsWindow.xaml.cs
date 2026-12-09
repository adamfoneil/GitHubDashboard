using System.ComponentModel;
using System.IO;
using System.Windows;
using GitHubDashboard.Core;
using Microsoft.Win32;

namespace GitHubDashboard.App;

public partial class SettingsWindow : Window
{
    private readonly Func<string, string, Task<bool>> applySettings;
    private bool saving;

    public SettingsWindow(string baseFolder, string defaultOwner, Func<string, string, Task<bool>> applySettings)
    {
        InitializeComponent();
        BaseFolderBox.Text = baseFolder;
        OwnerBox.Text = defaultOwner;
        this.applySettings = applySettings;
    }

    private void ChooseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder containing your repositories", Multiselect = false };
        if (Directory.Exists(BaseFolderBox.Text)) dialog.InitialDirectory = BaseFolderBox.Text;
        if (dialog.ShowDialog(this) == true) BaseFolderBox.Text = dialog.FolderName;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (saving) return;
        var folder = BaseFolderBox.Text.Trim();
        var owner = OwnerBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            StatusText.Text = "Choose an existing base folder.";
            BaseFolderBox.Focus();
            return;
        }
        if (!DashboardService.IsOwner(owner))
        {
            StatusText.Text = "Enter a GitHub owner of 1-39 letters, digits or hyphens, starting and ending with a letter or digit.";
            OwnerBox.Focus();
            return;
        }

        saving = true;
        SettingsPanel.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = false;
        StatusText.Text = "Scanning and saving settings...";
        var saved = false;
        try
        {
            saved = await applySettings(Path.GetFullPath(folder), owner);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            StatusText.Text = $"Could not save settings. Previous settings and discoveries have been kept. {ex.Message}";
            MessageBox.Show(this, StatusText.Text, "GitHub Dashboard", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            saving = false;
            SettingsPanel.IsEnabled = SaveButton.IsEnabled = CancelButton.IsEnabled = true;
        }
        if (saved) DialogResult = true;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        e.Cancel = saving;
    }
}
