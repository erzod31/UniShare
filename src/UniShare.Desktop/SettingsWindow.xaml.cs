using System.IO;
using System.Windows;

namespace UniShare.Desktop;

public partial class SettingsWindow : Window
{
    private readonly string _profileRoot;
    private readonly Action _onUpdates;
    private readonly Action _onDownloads;
    private readonly Action _onDirectSync;
    private readonly Action _onConflicts;
    private readonly Action _onRefreshMetadata;
    private readonly Action _onExportBackup;
    private readonly Action _onRestoreBackup;
    private readonly Action _onExportObsidian;
    private readonly Action _onImportObsidian;
    private readonly Action _onCycleTheme;
    private readonly Action _onCycleTextScale;
    private readonly Action _onCycleLanguage;
    private readonly Action _onToggleTranslation;
    private readonly Func<string> _getThemeLabel;
    private readonly Func<string> _getTextScaleLabel;
    private readonly Func<string> _getLanguageLabel;
    private readonly Func<bool> _getTranslationEnabled;

    public SettingsWindow(
        string profileRoot,
        Action onUpdates,
        Action onDownloads,
        Action onDirectSync,
        Action onConflicts,
        Action onRefreshMetadata,
        Action onExportBackup,
        Action onRestoreBackup,
        Action onExportObsidian,
        Action onImportObsidian,
        Action onCycleTheme,
        Action onCycleTextScale,
        Action onCycleLanguage,
        Action onToggleTranslation,
        Func<string> getThemeLabel,
        Func<string> getTextScaleLabel,
        Func<string> getLanguageLabel,
        Func<bool> getTranslationEnabled)
    {
        _profileRoot = profileRoot;
        _onUpdates = onUpdates;
        _onDownloads = onDownloads;
        _onDirectSync = onDirectSync;
        _onConflicts = onConflicts;
        _onRefreshMetadata = onRefreshMetadata;
        _onExportBackup = onExportBackup;
        _onRestoreBackup = onRestoreBackup;
        _onExportObsidian = onExportObsidian;
        _onImportObsidian = onImportObsidian;
        _onCycleTheme = onCycleTheme;
        _onCycleTextScale = onCycleTextScale;
        _onCycleLanguage = onCycleLanguage;
        _onToggleTranslation = onToggleTranslation;
        _getThemeLabel = getThemeLabel;
        _getTextScaleLabel = getTextScaleLabel;
        _getLanguageLabel = getLanguageLabel;
        _getTranslationEnabled = getTranslationEnabled;

        InitializeComponent();
        ProfilePathText.Text = _profileRoot;
        RefreshLabels();
        RefreshStorageSummary();
    }

    private void RefreshLabels()
    {
        ThemeButton.Content = _getThemeLabel();
        TextScaleButton.Content = _getTextScaleLabel();
        LanguageButton.Content = _getLanguageLabel();
        TranslationCheck.IsChecked = _getTranslationEnabled();
    }

    private void RefreshStorageSummary()
    {
        var dbBytes = SafeFileLength(Path.Combine(_profileRoot, "library.db")) +
            SafeFileLength(Path.Combine(_profileRoot, "library.db-wal"));
        var blobsBytes = SafeDirectoryBytes(Path.Combine(_profileRoot, "blobs"));
        var translationBytes = SafeDirectoryBytes(Path.Combine(_profileRoot, "translation-models")) +
            SafeFileLength(Path.Combine(_profileRoot, "translation-cache.json"));

        StorageSummaryText.Text = UiLanguage.Choice == UiLanguageChoice.English
            ? $"Database: {FormatBytes(dbBytes)}  ·  Offline blobs (CAS): {FormatBytes(blobsBytes)}  ·  Translation cache/models: {FormatBytes(translationBytes)}"
            : $"Base de datos: {FormatBytes(dbBytes)}  ·  Archivos offline (CAS): {FormatBytes(blobsBytes)}  ·  Caché/modelos de traducción: {FormatBytes(translationBytes)}";
        ClearTranslationCacheButton.IsEnabled = translationBytes > 0;
    }

    private static long SafeFileLength(string path) =>
        File.Exists(path) ? new FileInfo(path).Length : 0;

    private static long SafeDirectoryBytes(string path)
    {
        if (!Directory.Exists(path))
        {
            return 0;
        }

        long total = 0;
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            try
            {
                total += new FileInfo(file).Length;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return total;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes} B";
        }
        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024.0:0.0} KB";
        }
        if (bytes < 1024L * 1024 * 1024)
        {
            return $"{bytes / (1024.0 * 1024.0):0.00} MB";
        }
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):0.00} GB";
    }

    private void RunAndClose(Action action)
    {
        Close();
        action();
    }

    private void DirectSync_Click(object sender, RoutedEventArgs e) => RunAndClose(_onDirectSync);
    private void Updates_Click(object sender, RoutedEventArgs e) => RunAndClose(_onUpdates);
    private void Downloads_Click(object sender, RoutedEventArgs e) => RunAndClose(_onDownloads);
    private void Conflicts_Click(object sender, RoutedEventArgs e) => RunAndClose(_onConflicts);
    private void RefreshMetadata_Click(object sender, RoutedEventArgs e) => RunAndClose(_onRefreshMetadata);
    private void ExportBackup_Click(object sender, RoutedEventArgs e) => RunAndClose(_onExportBackup);
    private void RestoreBackup_Click(object sender, RoutedEventArgs e) => RunAndClose(_onRestoreBackup);
    private void ExportObsidian_Click(object sender, RoutedEventArgs e) => RunAndClose(_onExportObsidian);
    private void ImportObsidian_Click(object sender, RoutedEventArgs e) => RunAndClose(_onImportObsidian);

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        _onCycleTheme();
        RefreshLabels();
    }

    private void TextScale_Click(object sender, RoutedEventArgs e)
    {
        _onCycleTextScale();
        RefreshLabels();
    }

    private void Language_Click(object sender, RoutedEventArgs e)
    {
        _onCycleLanguage();
        RefreshLabels();
        RefreshStorageSummary();
    }

    private void Translation_Click(object sender, RoutedEventArgs e)
    {
        _onToggleTranslation();
        RefreshLabels();
    }

    private void ClearTranslationCache_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var modelsDir = Path.Combine(_profileRoot, "translation-models");
            if (Directory.Exists(modelsDir))
            {
                Directory.Delete(modelsDir, recursive: true);
            }
            var cacheFile = Path.Combine(_profileRoot, "translation-cache.json");
            if (File.Exists(cacheFile))
            {
                File.Delete(cacheFile);
            }
            RefreshStorageSummary();
        }
        catch (IOException error)
        {
            MessageBox.Show(this, error.Message, UiLanguage.T("Ajustes de UniShare"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
