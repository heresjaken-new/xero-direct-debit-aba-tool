namespace DirectDebitTool.Core;

public static class FileUtil
{
    /// <summary>
    /// Writes to a temp file, flushes it to disk, rotates up to <paramref name="backups"/> copies
    /// of the previous version (path.bak1 = newest) and then swaps the new file in.
    /// </summary>
    public static void WriteAtomic(string path, byte[] bytes, int backups)
    {
        var tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(bytes);
            fs.Flush(flushToDisk: true);
        }

        if (backups > 0 && File.Exists(path))
        {
            for (int i = backups; i >= 2; i--)
            {
                var src = $"{path}.bak{i - 1}";
                if (File.Exists(src)) File.Move(src, $"{path}.bak{i}", overwrite: true);
            }
            File.Copy(path, path + ".bak1", overwrite: true);
        }

        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>Where the app keeps its files. Everything is relative to the exe folder so the whole folder is portable.</summary>
public sealed class AppPaths(string baseDir)
{
    public const string DefaultOutputFolder = "ABA Files";

    public string BaseDir { get; } = Path.GetFullPath(baseDir);
    public string SettingsPath => Path.Combine(BaseDir, "settings.json");
    public string DataDir => Path.Combine(BaseDir, "Data");
    public string VaultPath => Path.Combine(DataDir, "vault.dat");
    public string LockPath => Path.Combine(DataDir, "vault.lock");

    public string ResolveOutputDir(AppSettings s)
    {
        var folder = string.IsNullOrWhiteSpace(s.OutputFolder) ? DefaultOutputFolder : s.OutputFolder.Trim();
        return Path.IsPathRooted(folder) ? folder : Path.GetFullPath(Path.Combine(BaseDir, folder));
    }

    /// <summary>
    /// Uses "--home &lt;dir&gt;" or the DDTOOL_HOME environment variable when given,
    /// otherwise the folder the exe lives in.
    /// </summary>
    public static AppPaths Resolve(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i] == "--home") return new AppPaths(args[i + 1]);

        var env = Environment.GetEnvironmentVariable("DDTOOL_HOME");
        if (!string.IsNullOrWhiteSpace(env)) return new AppPaths(env);

        var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        return new AppPaths(exeDir);
    }

    /// <summary>OneDrive conflict copies of the vault (e.g. "vault-LAPTOP.dat").</summary>
    public IEnumerable<string> FindConflictCopies() =>
        Directory.Exists(DataDir)
            ? Directory.EnumerateFiles(DataDir, "vault*.dat")
                .Where(f => !string.Equals(Path.GetFileName(f), "vault.dat", StringComparison.OrdinalIgnoreCase))
            : [];
}
