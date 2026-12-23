using System.IO;
using System.Text.Json;
using MediaManager.Core.Configuration;

namespace MediaManager.App;

public static class ConfigurationLoader
{
    public static AppOptions Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(path)) return Normalize(AppOptions.CreateDefault());

        try
        {
            var options = JsonSerializer.Deserialize<AppOptions>(
                File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (options == null || options.FileTypes.Count == 0) return Normalize(AppOptions.CreateDefault());
            return Normalize(options);
        }
        catch (Exception)
        {
            return Normalize(AppOptions.CreateDefault());
        }
    }

    private static AppOptions Normalize(AppOptions options)
    {
        options.DatabasePath = Resolve(options.DatabasePath);
        options.ArchiveRoot = Resolve(options.ArchiveRoot);
        options.LogDirectory = Resolve(options.LogDirectory);
        if (!string.IsNullOrWhiteSpace(options.FfprobePath))
            options.FfprobePath = Resolve(options.FfprobePath);
        return options;
    }

    private static string Resolve(string path)
        => Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, path));
}
