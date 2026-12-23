namespace MediaManager.Core.Services;

public static class ExecutableLocator
{
    public static string? Resolve(string? configuredPath, string executableName)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            var configured = Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(AppContext.BaseDirectory, configuredPath);
            var fullPath = Path.GetFullPath(configured);
            if (File.Exists(fullPath)) return fullPath;
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(path))
        {
            foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                var found = FindInDirectory(directory, executableName);
                if (found != null) return found;
            }
        }

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            var found = FindInDirectory(Path.Combine(programFiles, "ffmpeg", "bin"), executableName);
            if (found != null) return found;
        }

        return FindInDirectory(AppContext.BaseDirectory, executableName);
    }

    private static string? FindInDirectory(string directory, string executableName)
    {
        if (!Directory.Exists(directory)) return null;

        var candidates = GetCandidateNames(executableName);

        foreach (var candidate in candidates)
        {
            var path = Path.Combine(directory, candidate);
            if (File.Exists(path)) return path;
        }

        return null;
    }

    private static string[] GetCandidateNames(string executableName)
    {
        var name = Path.GetFileName(executableName);
        if (!OperatingSystem.IsWindows()) return [name];

        string[] knownExtensions = [".exe", ".cmd", ".bat"];
        if (knownExtensions.Any(ext => name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
            return [name];

        return [name + ".exe", name];
    }
}
