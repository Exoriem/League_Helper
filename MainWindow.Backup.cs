using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace LolWpfApp;

/// <summary>Eksport i import danych do pliku.</summary>
public partial class MainWindow
{
    private const string BackupFilter = "League Helper data (*.json)|*.json|All files (*.*)|*.*";

    private BackupData? _import; // wczytany plik, który czeka na wybór części do importu

    private BackupData CreateBackup(bool picks, bool bans, bool runes, bool settings)
    {
        var draft = CurrentDraft();
        return new BackupData
        {
            Picks = picks ? draft.Picks : null,
            Bans = bans ? draft.Bans : null,
            Runes = runes ? _presets : null,
            Settings = settings ? _settings : null,
        };
    }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        var data = CreateBackup(ExportPicks.IsChecked == true, ExportBans.IsChecked == true,
            ExportRunes.IsChecked == true, ExportSettings.IsChecked == true);
        if (data.IsEmpty)
        {
            SetBackupStatus(ExportStatus, "Select at least one thing to export.", isError: true);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export League Helper data",
            FileName = $"LeagueHelper {DateTime.Now:yyyy-MM-dd}.json",
            Filter = BackupFilter,
        };
        if (dialog.ShowDialog(this) != true) return;

        bool saved = AppStorage.SaveTo(dialog.FileName, data);
        SetBackupStatus(ExportStatus, saved ? $"Saved to {dialog.FileName}" : "Could not write this file.", isError: !saved);
    }

    private void ChooseImport_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import League Helper data", Filter = BackupFilter };
        if (dialog.ShowDialog(this) != true) return;

        ImportPanel.Visibility = Visibility.Collapsed;
        try { _import = BackupData.Read(dialog.FileName); }
        catch (Exception ex)
        {
            Debug.WriteLine($"Import: {ex}");
            _import = null;
        }
        if (_import == null || _import.IsEmpty)
        {
            SetBackupStatus(ImportStatus, "This file has no League Helper data.", isError: true);
            return;
        }

        Offer(ImportPicks, "Picks", _import.Picks?.Values.Sum(l => l.Count));
        Offer(ImportBans, "Bans", _import.Bans?.Values.Sum(l => l.Count));
        Offer(ImportRunes, "Runes and spells", _import.Runes?.Count);
        Offer(ImportSettings, "App settings", _import.Settings == null ? null : 0);
        ImportPanel.Visibility = Visibility.Visible;
        SetBackupStatus(ImportStatus, Path.GetFileName(dialog.FileName), isError: false);

        static void Offer(CheckBox box, string name, int? count)
        {
            box.Content = count > 0 ? $"{name} ({count})" : name;
            box.IsEnabled = count != null;
            box.IsChecked = count != null;
        }
    }

    private void Import_Click(object sender, RoutedEventArgs e)
    {
        if (_import is not { } data) return;
        bool picks = ImportPicks.IsChecked == true, bans = ImportBans.IsChecked == true;
        bool runes = ImportRunes.IsChecked == true, settings = ImportSettings.IsChecked == true;
        if (!picks && !bans && !runes && !settings)
        {
            SetBackupStatus(ImportStatus, "Select at least one thing to import.", isError: true);
            return;
        }

        // Import nadpisuje dane, więc najpierw kopia obecnych
        if (!AppStorage.Save(AppStorage.BeforeImportFile, CreateBackup(true, true, true, true)))
        {
            SetBackupStatus(ImportStatus, "Import stopped: could not back up your current data.", isError: true);
            return;
        }

        bool saved = true;
        if (picks || bans)
        {
            var draft = CurrentDraft();
            if (picks) draft.Picks = data.Picks!;
            if (bans) draft.Bans = data.Bans!;
            ShowDraft(draft);
            saved &= AppStorage.Save(AppStorage.DraftFile, CurrentDraft());
        }
        if (runes)
        {
            // Runy championów, których nie ma w pliku, zostają
            _presets.RemoveAll(p => data.Runes!.Any(r => r.ChampionId == p.ChampionId));
            _presets.AddRange(data.Runes!);
            _runesDoneFor = 0;
            saved &= AppStorage.Save(AppStorage.RunesFile, _presets);
        }
        if (settings)
        {
            _settings = data.Settings!;
            ShowSettings();
            saved &= AppStorage.Save(AppStorage.SettingsFile, _settings);
        }
        RefreshChampions();
        if (runes && RunePicker.Selected is { } champion && data.Runes!.Any(r => r.ChampionId == champion.Id))
            LoadPresetIntoEditor(champion);

        CancelImport();
        SetBackupStatus(ImportStatus, saved
            ? $"Import finished. Your previous data is in {AppStorage.BeforeImportFile} in the data folder."
            : "Imported, but could not write to the data folder.", isError: !saved);
    }

    private void CancelImport_Click(object sender, RoutedEventArgs e)
    {
        CancelImport();
        ImportStatus.Text = "";
    }

    private void CancelImport()
    {
        _import = null;
        ChooseImportButton.Focus(); // przycisk z fokusem zaraz zniknie
        ImportPanel.Visibility = Visibility.Collapsed;
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppStorage.Folder);
        OpenUrl(AppStorage.Folder);
    }

    private void SetBackupStatus(TextBlock target, string message, bool isError)
    {
        target.Text = message;
        target.Foreground = (Brush)FindResource(isError ? "DangerTextBrush" : "OnBrush");
    }
}
