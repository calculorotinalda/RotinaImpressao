namespace RotinaImpressao.Infrastructure;

public static class AppPaths
{
    public static string DataRoot
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RotinaImpressao");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string LogsDirectory
    {
        get
        {
            var dir = Path.Combine(DataRoot, "logs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string ExportsDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RotinaImpressao",
                "Exports");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string BackupsDirectory
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RotinaImpressao",
                "Backups");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFilePath => Path.Combine(DataRoot, "settings.json");
    public static string WebView2UserDataFolder => Path.Combine(DataRoot, "WebView2");
    public static string UiCacheFolder => Path.Combine(DataRoot, "ui-cache");
}
