using System.IO;
using System.Text.Json;

namespace GitHubDashboard.App;

public sealed record WindowStateData(double Left, double Top, double Width, double Height, System.Windows.WindowState State)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public static WindowStateData? Load(string configPath)
    {
        try
        {
            if (!File.Exists(configPath)) return null;
            var json = File.ReadAllText(configPath);
            return JsonSerializer.Deserialize<WindowStateData>(json);
        }
        catch { return null; }
    }

    public void Save(string configPath)
    {
        try
        {
            var directory = Path.GetDirectoryName(configPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                Directory.CreateDirectory(directory);
            var json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(configPath, json);
        }
        catch { }
    }
}
