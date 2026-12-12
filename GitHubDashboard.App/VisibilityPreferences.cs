using System.IO;
using System.Text.Json;

namespace GitHubDashboard.App;

public sealed class VisibilityPreferences
{
    private readonly string path;
    private HashSet<string> hiddenFolders;

    public VisibilityPreferences(string path)
    {
        this.path = path;
        try
        {
            var folders = JsonSerializer.Deserialize<string[]>(File.ReadAllText(path)) ?? [];
            hiddenFolders = new HashSet<string>(folders.Where(folder => !string.IsNullOrWhiteSpace(folder)),
                StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            hiddenFolders = new(StringComparer.OrdinalIgnoreCase);
        }
    }

    public bool IsVisible(string folder) => !hiddenFolders.Contains(folder);

    public void SetVisible(string folder, bool visible)
    {
        var updated = new HashSet<string>(hiddenFolders, StringComparer.OrdinalIgnoreCase);
        if (visible) updated.Remove(folder);
        else updated.Add(folder);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(updated, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temporary, path, true);
            hiddenFolders = updated;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
