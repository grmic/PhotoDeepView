using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Séries et projets, sauvegarde et transfert de la base (v1.5).</summary>
public partial class MainViewModel
{
    /// <summary>Série affichée dans la liste (pour « Retirer de la série »), ou null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSeriesShown))]
    public partial PhotoSeries? ShownSeries { get; private set; }

    public bool IsSeriesShown => ShownSeries is not null;

    /// <summary>Affiche une série dans la liste, dans son ordre.</summary>
    public void ShowSeries(PhotoSeries series)
    {
        IReadOnlyList<long> ids;
        using (var db = new PhotoDatabase(DatabasePath)) ids = db.GetSeriesPhotoIds(series.Id);
        ShowPhotos(ids, L.F("série « {0} »", series.Name));
        ShownSeries = series;
    }

    public IReadOnlyList<PhotoSeries> GetSeries()
    {
        using var db = new PhotoDatabase(DatabasePath);
        return db.GetSeries();
    }

    /// <summary>Ajoute des photos à une série existante ou nouvelle (nom). Renvoie le message pour la barre d'état.</summary>
    public string AddToSeries(string name, IReadOnlyList<long> photoIds)
    {
        using var db = new PhotoDatabase(DatabasePath);
        if (db.FindSeries(name) is { } existing)
        {
            var added = db.AddToSeries(existing.Id, photoIds);
            return Status = L.F("{0} photo(s) ajoutée(s) à la série « {1} ».", added, existing.Name);
        }
        db.CreateSeries(name, photoIds);
        return Status = L.F("Série « {0} » créée avec {1} photo(s).", name.Trim(), photoIds.Count);
    }

    /// <summary>Retire les photos choisies de la série affichée ; elles restent dans la base.</summary>
    public void RemoveFromShownSeries(IReadOnlyList<PhotoItemViewModel> items)
    {
        if (ShownSeries is not { } series || items.Count == 0) return;
        using (var db = new PhotoDatabase(DatabasePath)) db.RemoveFromSeries(series.Id, items.Select(i => i.Photo.Id));
        foreach (var item in items) Results.Remove(item);
        SearchSummary = L.F("{0} photo(s) : {1}", Results.Count, L.F("série « {0} »", series.Name));
        Status = L.F("{0} photo(s) retirée(s) de la série « {1} ». Elles restent dans la base.", items.Count, series.Name);
    }

    /// <summary>Range la série affichée dans l'ordre actuel de la liste (après tri ou déplacement).</summary>
    public void MoveInShownSeries(PhotoItemViewModel item, int delta)
    {
        if (ShownSeries is not { } series) return;
        var index = Results.IndexOf(item);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= Results.Count) return;
        Results.Move(index, target);
        using var db = new PhotoDatabase(DatabasePath);
        db.ReorderSeries(series.Id, Results.Select(r => r.Photo.Id).ToList());
        SelectedItem = item;
    }

    /// <summary>Crée une archive de la base ouverte (base + description, sans les photos).</summary>
    public async Task<string?> ExportArchiveAsync(string archivePath, string appVersion)
    {
        if (!File.Exists(DatabasePath)) return L.T("La base est vide : rien à sauvegarder.");
        var folders = Settings.EffectivePhotoFolders.Select(f => f.Path).ToList();
        try
        {
            Status = L.T("Création de l'archive…");
            var manifest = await Task.Run(() => DatabaseArchive.Export(DatabasePath, archivePath, folders, appVersion));
            Status = L.F("Archive enregistrée : {0} ({1} photo(s)). Les photos elles-mêmes n'y sont pas : copiez-les à part.", archivePath, manifest.Photos);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            return Status = L.F("Impossible de créer l'archive : {0}", ex.Message);
        }
    }

    /// <summary>Importe une archive dans <paramref name="destination"/> (la base ouverte ou un nouveau fichier), puis l'ouvre.</summary>
    public async Task<string?> ImportArchiveAsync(string archivePath, string destination, IReadOnlyList<RootMapping> mappings, bool allowNetworkPaths = false)
    {
        if (IsRunning) return Status = L.T("Arrêtez la tâche en cours avant d'importer une base.");
        try
        {
            Status = L.T("Importation de l'archive…");
            SelectedItem = null;
            ResetResults();
            var result = await Task.Run(() => DatabaseArchive.Import(archivePath, destination, mappings, allowNetworkPaths));
            if (OpenDatabase(result.DatabasePath, create: false) is { } error) return Status = error;
            RememberMappings(mappings); // 2.7 : proposées la fois suivante
            var parts = new List<string> { L.F("Base importée : {0} photo(s).", result.Photos) };
            if (result.Remapped > 0) parts.Add(L.F("{0} chemin(s) adapté(s) à cet ordinateur.", result.Remapped));
            if (result.Conflicts > 0) parts.Add(L.F("{0} chemin(s) laissé(s) tel(s) quel(s) (déjà présent(s)).", result.Conflicts));
            if (result.MissingFiles > 0) parts.Add(L.F("{0} fichier(s) introuvable(s) à leur nouveau chemin : vérifiez les dossiers.", result.MissingFiles));
            if (result.BackupPath is not null) parts.Add(L.F("Ancienne base sauvegardée : {0}", result.BackupPath));
            Status = string.Join(" ", parts);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            ShowKeywordResultsSafe();
            return Status = L.F("Importation impossible : {0}", ex.Message);
        }
    }

    private void ShowKeywordResultsSafe()
    {
        try
        {
            ShowKeywordResults();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException)
        {
        }
    }
}
