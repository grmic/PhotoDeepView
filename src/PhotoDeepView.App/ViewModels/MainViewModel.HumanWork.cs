using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>2.6 : sauvegarde du travail humain et corbeille de la base.</summary>
public partial class MainViewModel
{
    private Avalonia.Threading.DispatcherTimer? _housekeepingTimer;
    private int _backupRunning;

    public static string AppVersion =>
        typeof(MainViewModel).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "?";

    /// <summary>Dossier des sauvegardes du travail humain de la base ouverte.</summary>
    public string HumanWorkFolder => HumanWorkBackup.FolderFor(DatabasePath, Settings.HumanWorkBackupFolder);

    /// <summary>
    /// À l'ouverture d'une base, puis toutes les heures : corbeille vidée de ce qui a dépassé le délai, et sauvegarde
    /// automatique du travail humain si elle est activée et que quelque chose a changé.
    /// </summary>
    private void StartHousekeeping()
    {
        _ = HousekeepingAsync(opening: true);
        if (_housekeepingTimer is not null) return;
        _housekeepingTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromHours(1) };
        _housekeepingTimer.Tick += (_, _) => _ = HousekeepingAsync();
        _housekeepingTimer.Start();
    }

    private async Task HousekeepingAsync(bool opening = false)
    {
        if (_shuttingDown || !File.Exists(DatabasePath)) return;
        var path = DatabasePath;
        var days = Settings.EffectiveTrashRetentionDays;
        try
        {
            var classified = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                db.PurgeTrash(days);
                // 2.10.7 : journal WAL vidé régulièrement, pas seulement à la fermeture. 2.10.11 : à l'ouverture, avant toute
                // indexation, il est aussi remis à zéro, au cas où la fermeture précédente n'a pas pu le faire (tâche encore
                // en cours) ; si quelqu'un lit déjà la base, SQLite n'attend pas et rien n'est bloqué.
                db.CheckpointWal(truncate: opening);
                // 2.10.1 : photos indexées avant la 2.10 classées d'après leurs métadonnées enregistrées, sans relire les fichiers.
                return db.ClassifyNaturesFromStoredMetadata(_shutdownCts.Token);
            }, _shutdownCts.Token);
            if (classified > 0) Detail.ReloadNature(); // la fiche affichée était peut-être encore sans nature
            await SuggestNatureAnalysisAsync();
        }
        catch (OperationCanceledException) when (_shuttingDown)
        {
            return; // fermeture : le classement reprendra au prochain démarrage
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            Core.Diagnostics.ErrorLog.Report(L.T("Corbeille"), ex);
        }
        if (Settings.HumanWorkAutoBackup && !_shuttingDown) await BackupHumanWorkAsync(automatic: true);
    }

    /// <summary>Écrit la sauvegarde du travail humain du jour (si elle a changé). Renvoie un message, ou null.</summary>
    public async Task<string?> BackupHumanWorkAsync(bool automatic = false, string? databasePath = null)
    {
        var path = databasePath ?? DatabasePath;
        if (!File.Exists(path) || Interlocked.Exchange(ref _backupRunning, 1) == 1) return null;
        var folder = HumanWorkBackup.FolderFor(path, Settings.HumanWorkBackupFolder);
        try
        {
            var written = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                return HumanWorkBackup.Run(db, folder, appVersion: AppVersion);
            });
            var message = written is null
                ? L.T("Travail humain : rien n'a changé depuis la dernière sauvegarde.")
                : L.F("Travail humain sauvegardé : {0}", written);
            if (!automatic || written is not null) Status = message;
            return message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            var message = L.F("Sauvegarde du travail humain impossible : {0}", Core.Diagnostics.ErrorLog.Report(L.T("Travail humain"), ex));
            Status = message;
            return message;
        }
        finally
        {
            Interlocked.Exchange(ref _backupRunning, 0);
        }
    }

    public void SetHumanWorkBackup(bool enabled, string? folder)
    {
        SaveSettings(Settings with { HumanWorkAutoBackup = enabled, HumanWorkBackupFolder = folder ?? Settings.HumanWorkBackupFolder });
        OnPropertyChanged(nameof(HumanWorkFolder));
    }

    public void SetTrashRetentionDays(int days)
    {
        if (days != Settings.TrashRetentionDays) SaveSettings(Settings with { TrashRetentionDays = Math.Clamp(days, 1, 365) });
    }

    /// <summary>Aperçu d'une réapplication (rien n'est écrit).</summary>
    public async Task<HumanWorkReport> PreviewHumanWorkAsync(HumanWorkFile file)
    {
        var path = DatabasePath;
        return await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return db.PreviewHumanWork(file);
        });
    }

    /// <summary>Réapplique une sauvegarde du travail humain. Une sauvegarde de la base actuelle est faite avant.</summary>
    public async Task<HumanWorkReport> ApplyHumanWorkAsync(HumanWorkFile file, bool replaceConflicts)
    {
        await BackupHumanWorkAsync(automatic: true);
        var path = DatabasePath;
        var report = await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            var r = db.ApplyHumanWork(file, replaceConflicts);
            db.SyncKeywords();
            return r;
        });
        LoadCollections();
        LoadSavedQueries();
        RefreshAfterExternalChange();
        Status = L.F("Travail humain réappliqué : {0} photo(s) complétée(s) sur {1} reconnue(s).", report.Applied, report.Matched);
        return report;
    }

    // ---------- Corbeille ----------

    /// <summary>Met des photos à la corbeille (base seulement : les fichiers ne sont jamais touchés).</summary>
    private int TrashPhotos(PhotoDatabase db, IReadOnlyCollection<long> ids, string reason)
    {
        var count = db.MoveToTrash(ids, reason);
        foreach (var item in Results.Where(r => ids.Contains(r.Photo.Id)).ToList()) Results.Remove(item);
        if (SelectedItem is not null && ids.Contains(SelectedItem.Photo.Id)) SelectedItem = null;
        return count;
    }

    public IReadOnlyList<TrashEntry> GetTrash()
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetTrash();
    }

    /// <summary>Remet des photos de la corbeille dans la base. Renvoie le message à afficher.</summary>
    public string RestoreFromTrash(IReadOnlyList<long> trashIds)
    {
        int restored = 0, merged = 0;
        using (var db = new PhotoDatabase(DatabasePath))
        {
            foreach (var id in trashIds)
            {
                var (outcome, _) = db.RestoreFromTrash(id);
                if (outcome == RestoreOutcome.Restored) restored++;
                else if (outcome == RestoreOutcome.Merged) merged++;
            }
        }
        RefreshAfterExternalChange();
        Status = L.F("{0} photo(s) restaurée(s) depuis la corbeille.", restored + merged)
                 + (merged > 0 ? " " + L.F("{0} avaient été indexées à nouveau : leur travail humain a été réappliqué sur la nouvelle fiche.", merged) : string.Empty);
        return Status;
    }

    public int DeleteFromTrash(IReadOnlyList<long> trashIds)
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.DeleteFromTrash(trashIds);
    }

    /// <summary>Base modifiée par une autre fenêtre : liste et emplacements refaits.</summary>
    public void RefreshAfterExternalChange()
    {
        RefreshLocations();
        _ = SearchAsync();
    }
}
