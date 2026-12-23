using System.Globalization;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>2.7 : table de correspondance des emplacements (base ouverte et archives importées).</summary>
public partial class MainViewModel
{
    /// <summary>Dossiers racine des photos de la base ouverte, avec leur nombre de photos.</summary>
    public IReadOnlyList<(string Root, int Photos)> GetLocationRoots()
    {
        if (!File.Exists(DatabasePath)) return [];
        using var db = new PhotoDatabase(DatabasePath);
        return PathRemapper.FindRoots(db.GetAllPaths(), PhotoFolderPaths);
    }

    private IReadOnlyList<string> PhotoFolderPaths => Settings.EffectivePhotoFolders.Select(f => f.Path).ToList();

    /// <summary>Correspondances déjà utilisées, proposées pour les mêmes dossiers.</summary>
    public IReadOnlyList<RootMapping> RememberedMappings => Settings.LocationMappings;

    /// <summary>Dossier proposé pour un ancien dossier (correspondance déjà utilisée, ou dossier de photos du même nom).</summary>
    public string? SuggestMapping(string from) => LocationMapping.Suggest(from, Settings.LocationMappings, PhotoFolderPaths);

    /// <summary>Aperçu sur la base ouverte : rien n'est modifié.</summary>
    public Task<MappingPreview> PreviewMappingAsync(IReadOnlyList<RootMapping> mappings, bool allowNetwork, CancellationToken cancellationToken = default)
    {
        var path = DatabasePath;
        var folders = PhotoFolderPaths;
        return Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            return LocationMapping.Preview(db.GetAllPaths(), db.GetLightroomCatalogs(), mappings, folders, allowNetwork, cancellationToken: cancellationToken);
        }, cancellationToken);
    }

    private (string Archive, IReadOnlyList<string> Photos, IReadOnlyList<string> Catalogs)? _archiveContent;

    /// <summary>Aperçu sur une archive à importer (sa base est extraite et vérifiée une fois, puis gardée en mémoire).</summary>
    public Task<MappingPreview> PreviewArchiveMappingAsync(string archive, IReadOnlyList<RootMapping> mappings, bool allowNetwork,
        CancellationToken cancellationToken = default)
    {
        var folders = PhotoFolderPaths;
        return Task.Run(() =>
        {
            if (_archiveContent is not { } content || content.Archive != archive)
            {
                var (photos, catalogs) = DatabaseArchive.ReadContent(archive);
                _archiveContent = content = (archive, photos, catalogs);
            }
            return LocationMapping.Preview(content.Photos, content.Catalogs, mappings, folders, allowNetwork, cancellationToken: cancellationToken);
        }, cancellationToken);
    }

    /// <summary>Garde les correspondances choisies pour les proposer la fois suivante.</summary>
    public void RememberMappings(IReadOnlyList<RootMapping> mappings)
    {
        if (mappings.Count == 0) return;
        var list = Settings.LocationMappings
            .Where(m => !mappings.Any(n => string.Equals(n.From.TrimEnd('/', '\\'), m.From.TrimEnd('/', '\\'), StringComparison.OrdinalIgnoreCase)))
            .Concat(mappings).TakeLast(50).ToList();
        SaveSettings(Settings with { LocationMappings = list });
    }

    /// <summary>
    /// Applique la table à la base ouverte : copie de sécurité, chemins des photos, exclusions et catalogues adaptés,
    /// dossiers de photos à indexer mis à jour. Les fichiers ne sont ni copiés ni déplacés.
    /// </summary>
    public async Task<string> ApplyMappingAsync(IReadOnlyList<RootMapping> mappings)
    {
        if (IsRunning) return Status = L.T("Arrêtez la tâche en cours avant de changer les emplacements.");
        if (mappings.Count == 0) return Status = L.T("Aucun nouveau dossier indiqué : rien n'a été changé.");
        var path = DatabasePath;
        var (remapped, conflicts, backup) = await Task.Run(() =>
        {
            using var db = new PhotoDatabase(path);
            var copy = $"{path}.avant-emplacements-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.bak";
            db.BackupTo(copy);
            var (r, c) = db.RemapPaths(new PathRemapper(mappings));
            return (r, c, copy);
        });
        // Les dossiers à indexer suivent leurs photos.
        var remapper = new PathRemapper(mappings);
        var folders = Settings.EffectivePhotoFolders.Select(f => remapper.Map(f.Path) is { } moved ? f with { Path = moved } : f).ToList();
        SaveSettings(Settings with { PhotoFolders = folders });
        PhotoFolders.Clear();
        foreach (var f in folders) PhotoFolders.Add(new PhotoFolderItem(f, SavePhotoFolders));
        RememberMappings(mappings);
        RefreshLocations();
        await SearchAsync();
        var parts = new List<string> { L.F("{0} photo(s) reliée(s) à leur nouvel emplacement.", remapped) };
        if (conflicts > 0) parts.Add(L.F("{0} chemin(s) laissé(s) tel(s) quel(s) (déjà présent(s)).", conflicts));
        parts.Add(L.F("Copie de la base avant changement : {0}", backup));
        return Status = string.Join(" ", parts);
    }

    /// <summary>Résumé d'une ligne d'aperçu (« 120 retrouvées · 3 introuvables · 1 conflit · 2 catalogues »).</summary>
    public static string DescribeMappingRow(MappingRowPreview row)
    {
        var parts = new List<string> { L.F("{0} retrouvée(s)", row.Found) };
        if (row.Missing > 0) parts.Add(L.F("{0} introuvable(s)", row.Missing));
        if (row.Unchecked > 0) parts.Add(L.F("{0} non vérifiée(s) (réseau)", row.Unchecked));
        if (row.Conflicts > 0) parts.Add(L.F("{0} conflit(s) : chemin déjà dans la base", row.Conflicts));
        if (row.Catalogs > 0) parts.Add(L.F("catalogues Lightroom : {0}/{1}", row.CatalogsFound, row.Catalogs));
        return L.F("{0} photo(s) : {1}", row.Photos, string.Join(" · ", parts));
    }

    /// <summary>Résumé de l'aperçu entier.</summary>
    public static string DescribeMappingPreview(MappingPreview preview)
    {
        var lines = new List<string>
        {
            L.F("Après changement : {0} photo(s) sur {1} retrouvée(s) ; {2} conflit(s).", preview.Found, preview.TotalPhotos, preview.Conflicts),
        };
        if (preview.Catalogs > 0) lines.Add(L.F("Catalogues Lightroom retrouvés : {0} sur {1}.", preview.CatalogsFound, preview.Catalogs));
        if (preview.UnresolvedPhotos > 0)
        {
            lines.Add(L.F("Encore introuvables sans correspondance : {0} photo(s), dans {1}.", preview.UnresolvedPhotos,
                string.Join(", ", preview.Unresolved.Take(5).Select(u => $"{u.Root} ({u.Photos})"))));
        }
        if (preview.CatalogsMissing.Count > 0)
        {
            lines.Add(L.F("Catalogues introuvables : {0}", string.Join(", ", preview.CatalogsMissing.Take(5).Select(Path.GetFileName))));
        }
        return string.Join(Environment.NewLine, lines);
    }
}
