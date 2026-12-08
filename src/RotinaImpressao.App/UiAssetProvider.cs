using System.IO;
using System.Reflection;
using RotinaImpressao.Infrastructure;

namespace RotinaImpressao.App;

/// <summary>
/// Resolves UI assets from a local UI/ folder when present, or extracts embedded UI resources
/// into LocalAppData so single-file portable executables work 100% standalone.
/// </summary>
public static class UiAssetProvider
{
    public static string EnsureUiFolderReady()
    {
        // 1. Check alongside executable (installed mode or local build)
        var baseDir = AppContext.BaseDirectory;
        var localUi = Path.Combine(baseDir, "UI");
        if (File.Exists(Path.Combine(localUi, "index.html")))
            return localUi;

        // 2. Check dev repository root (when running from bin/Debug or bin/Release)
        var devUi = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "..", "UI"));
        if (File.Exists(Path.Combine(devUi, "index.html")))
            return devUi;

        // 3. Extract embedded UI resources to LocalAppData cache (Single-File Portable mode)
        var asm = Assembly.GetExecutingAssembly();
        var cacheDir = Path.Combine(AppPaths.UiCacheFolder, asm.GetName().Version?.ToString() ?? "1.0.0");
        Directory.CreateDirectory(cacheDir);

        const string prefix = "UI\\";
        const string prefixAlt = "UI/";

        foreach (var resourceName in asm.GetManifestResourceNames())
        {
            string? relative = null;
            if (resourceName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                relative = resourceName[prefix.Length..];
            else if (resourceName.StartsWith(prefixAlt, StringComparison.OrdinalIgnoreCase))
                relative = resourceName[prefixAlt.Length..];

            if (string.IsNullOrWhiteSpace(relative)) continue;

            var normalized = relative.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            var targetPath = Path.Combine(cacheDir, normalized);
            var parent = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);

            using var stream = asm.GetManifestResourceStream(resourceName);
            if (stream is null) continue;

            // Write if missing or length changed
            if (!File.Exists(targetPath) || new FileInfo(targetPath).Length != stream.Length)
            {
                using var fs = File.Create(targetPath);
                stream.CopyTo(fs);
            }
        }

        return cacheDir;
    }
}
