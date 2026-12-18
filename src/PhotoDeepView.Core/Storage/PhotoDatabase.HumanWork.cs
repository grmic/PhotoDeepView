using System.Globalization;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Storage;

/// <summary>
/// 2.6 : export et réapplication du travail humain (voir <see cref="HumanWorkFile"/>). La réapplication n'efface rien :
/// elle complète la base, et ne remplace une modification faite à la main dans la base que si on le demande.
/// </summary>
public sealed partial class PhotoDatabase
{
    // ---------- Export ----------

    /// <summary>Tout le travail humain de la base, ou seulement celui de ces photos (sans les éléments communs).</summary>
    public HumanWorkFile ExportHumanWork(IReadOnlyCollection<long>? onlyPhotos = null)
    {
        var ids = onlyPhotos?.ToHashSet() ?? PhotoIdsWithHumanWork();
        var photos = new List<HumanWorkPhoto>();
        var refs = new Dictionary<long, int>();
        foreach (var id in ids.Order())
        {
            if (ExportPhoto(id, photos.Count + 1) is not { } photo) continue;
            refs[id] = photo.Ref;
            photos.Add(photo);
        }
        if (onlyPhotos is not null)
        {
            return new HumanWorkFile { Photos = photos, ExportedUtc = DateTimeOffset.UtcNow, Database = System.IO.Path.GetFileName(FilePath) };
        }

        var series = GetSeries().Select(s => new HumanWorkSeries(s.Name, s.Note, s.CreatedUtc,
            GetSeriesPhotoIds(s.Id).Where(refs.ContainsKey).Select(id => refs[id]).ToList())).ToList();
        var state = LoadKeywordState(null);
        string[] PathOf(long id)
        {
            var path = new List<string>();
            for (long? k = id; k is not null && state.Nodes.TryGetValue(k.Value, out var node) && path.Count < 50; k = node.Parent)
            {
                path.Insert(0, node.Name);
            }
            return [.. path];
        }
        var pinned = new List<long>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id FROM keywords WHERE pinned = 1 ORDER BY id;";
            using var r = cmd.ExecuteReader();
            while (r.Read()) pinned.Add(r.GetInt64(0));
        }
        return new HumanWorkFile
        {
            ExportedUtc = DateTimeOffset.UtcNow,
            Database = System.IO.Path.GetFileName(FilePath),
            Photos = photos,
            Persons = GetPersons().Select(p => p.Name).ToList(),
            Series = series,
            KeywordTree = pinned.Select(id => new HumanWorkKeyword(PathOf(id))).ToList(),
            KeywordAliases = state.Aliases.OrderBy(a => a.Key, StringComparer.Ordinal)
                .Select(a => new HumanWorkAlias(a.Key, a.Value is { } target && state.Nodes.ContainsKey(target) ? PathOf(target) : null)).ToList(),
            Collections = GetCollections().Select(c => new HumanWorkCollection(c.Name, c.Query, c.NaturalLanguage, c.Precision,
                c.Locations?.Serialize(), c.Technical?.Serialize())).ToList(),
            Exclusions = GetExclusions().ToList(),
            SavedQueries = GetSavedQueries().Select(q => new HumanWorkQuery(q.Name, q.Query)).ToList(),
        };
    }

    /// <summary>Photos qui portent du travail humain.</summary>
    private HashSet<long> PhotoIdsWithHumanWork()
    {
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = """
            SELECT id FROM photos WHERE user_edited = 1 OR elements_edited = 1
            UNION SELECT photo_id FROM annotations
            UNION SELECT photo_id FROM faces WHERE person_id IS NOT NULL OR ignored = 1
            UNION SELECT photo_id FROM pending_faces
            UNION SELECT photo_id FROM photo_keywords WHERE source = 3
            UNION SELECT photo_id FROM print_records
            UNION SELECT photo_id FROM publish_texts
            UNION SELECT photo_id FROM description_translations WHERE user_edited = 1
            UNION SELECT photo_id FROM series_photos
            UNION SELECT photo_id FROM photo_nature WHERE user_edited = 1;
            """;
        using var r = cmd.ExecuteReader();
        var ids = new HashSet<long>();
        while (r.Read()) ids.Add(r.GetInt64(0));
        return ids;
    }

    private HumanWorkPhoto? ExportPhoto(long id, int reference)
    {
        if (GetById(id) is not { } photo) return null;
        var elements = GetElements(id);
        var annotations = GetAnnotations(id).Select(a => new HumanWorkAnnotation(a.Title, a.Prompt, a.Content, a.Model, a.CreatedUtc)).ToList();
        var names = GetPersons().ToDictionary(p => p.Id, p => p.Name);
        var faces = GetFacesOfPhoto(id).Where(f => f.PersonId is not null || f.Ignored)
            .Select(f => new HumanWorkFace(f.X, f.Y, f.Width, f.Height, f.PersonId is { } p && names.TryGetValue(p, out var n) ? n : null, f.Ignored))
            .ToList();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT x, y, w, h, person, ignored FROM pending_faces WHERE photo_id = $p;";
            cmd.Parameters.AddWithValue("$p", id);
            using var r = cmd.ExecuteReader();
            while (r.Read()) faces.Add(new HumanWorkFace(r.GetFloat(0), r.GetFloat(1), r.GetFloat(2), r.GetFloat(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetInt64(5) != 0));
        }
        var keywords = UserKeywordPaths(id);
        var prints = GetPrintRecords(id).Select(p => p with { Id = 0, PhotoId = 0 }).ToList();
        var publish = GetPublishTexts(id).Select(t => new HumanWorkText(t.Kind, t.Language, t.Text, t.Model)).ToList();
        var translations = GetTranslations(id).Where(t => t.UserEdited).Select(t => new HumanWorkText(null, t.Language, t.Text, t.Model)).ToList();
        return new HumanWorkPhoto
        {
            Ref = reference,
            Sha256 = photo.Sha256,
            Path = photo.Path,
            SizeBytes = photo.SizeBytes,
            TakenAt = photo.TakenAt,
            Edited = photo.UserEdited
                ? new HumanWorkRecord(photo.Description, photo.TakenAt, photo.CameraModel, photo.Latitude, photo.Longitude, photo.ColorMode)
                : null,
            Elements = elements.UserEdited ? Content.PhotoElements.Format(elements.Groups) : null,
            Nature = GetNature(id) is { UserEdited: true } nature ? Core.Nature.Natures.Id(nature.Nature) : null,
            Annotations = annotations.Count > 0 ? annotations : null,
            Faces = faces.Count > 0 ? faces : null,
            Keywords = keywords.Count > 0 ? keywords : null,
            Prints = prints.Count > 0 ? prints : null,
            PublishTexts = publish.Count > 0 ? publish : null,
            Translations = translations.Count > 0 ? translations : null,
        };
    }

    private List<string[]> UserKeywordPaths(long photoId)
    {
        var state = LoadKeywordState(null);
        var list = new List<string[]>();
        using var cmd = _connection.CreateCommand();
        cmd.CommandText = "SELECT keyword_id FROM photo_keywords WHERE photo_id = $p AND source = 3 ORDER BY keyword_id;";
        cmd.Parameters.AddWithValue("$p", photoId);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var path = new List<string>();
            for (long? k = r.GetInt64(0); k is not null && state.Nodes.TryGetValue(k.Value, out var node) && path.Count < 50; k = node.Parent)
            {
                path.Insert(0, node.Name);
            }
            if (path.Count > 0) list.Add([.. path]);
        }
        return list;
    }

    // ---------- Réapplication ----------

    /// <summary>Photo de la base qui correspond à chaque photo du fichier, et comment elle a été reconnue.</summary>
    private Dictionary<int, (long Id, int How)> MatchHumanWork(IReadOnlyList<HumanWorkPhoto> photos)
    {
        var bySha = new Dictionary<string, List<(long Id, string Path)>>(StringComparer.OrdinalIgnoreCase);
        var byPath = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<(string, long), List<long>>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT id, path, sha256, size_bytes FROM photos;";
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var (id, path, sha, size) = (r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3));
                if (!bySha.TryGetValue(sha, out var list)) bySha[sha] = list = [];
                list.Add((id, path));
                byPath[path] = id;
                var key = (System.IO.Path.GetFileName(path.Replace('\\', '/')).ToUpperInvariant(), size);
                if (!byName.TryGetValue(key, out var named)) byName[key] = named = [];
                named.Add(id);
            }
        }
        var used = new HashSet<long>();
        var result = new Dictionary<int, (long, int)>();
        foreach (var p in photos)
        {
            // 1. Même contenu (empreinte) : la copie au même nom de fichier de préférence.
            if (bySha.TryGetValue(p.Sha256, out var same))
            {
                var pick = same.Where(s => !used.Contains(s.Id))
                    .OrderBy(s => string.Equals(s.Path, p.Path, StringComparison.OrdinalIgnoreCase) ? 0
                        : string.Equals(System.IO.Path.GetFileName(s.Path.Replace('\\', '/')), p.FileName, StringComparison.OrdinalIgnoreCase) ? 1 : 2)
                    .Select(s => (long?)s.Id).FirstOrDefault() ?? same[0].Id;
                result[p.Ref] = (pick, 0);
                used.Add(pick);
                continue;
            }
            // 2. Même chemin (fichier retouché depuis : son empreinte a changé).
            if (byPath.TryGetValue(p.Path, out var atPath))
            {
                result[p.Ref] = (atPath, 1);
                used.Add(atPath);
                continue;
            }
            // 3. Même nom de fichier et même taille, s'il n'y en a qu'un.
            if (byName.TryGetValue((p.FileName.ToUpperInvariant(), p.SizeBytes), out var named) && named.Count(n => !used.Contains(n)) == 1)
            {
                var id = named.First(n => !used.Contains(n));
                result[p.Ref] = (id, 2);
                used.Add(id);
            }
        }
        return result;
    }

    /// <summary>Ce que donnerait la réapplication, sans rien écrire.</summary>
    public HumanWorkReport PreviewHumanWork(HumanWorkFile file)
    {
        var matches = MatchHumanWork(file.Photos);
        var conflicts = 0;
        foreach (var p in file.Photos)
        {
            if (p.Edited is null || !matches.TryGetValue(p.Ref, out var m) || GetById(m.Id) is not { UserEdited: true } current) continue;
            if (!SameRecord(current, p.Edited)) conflicts++;
        }
        return Report(file, matches) with { Conflicts = conflicts };
    }

    private static HumanWorkReport Report(HumanWorkFile file, Dictionary<int, (long Id, int How)> matches) => new()
    {
        Photos = file.Photos.Count,
        BySha256 = matches.Values.Count(m => m.How == 0),
        ByPath = matches.Values.Count(m => m.How == 1),
        ByName = matches.Values.Count(m => m.How == 2),
        Unmatched = file.Photos.Where(p => !matches.ContainsKey(p.Ref)).Select(p => p.Path).ToList(),
        Series = file.Series.Count,
        Collections = file.Collections.Count,
        Persons = file.Persons.Count,
    };

    private static bool SameRecord(PhotoRecord current, HumanWorkRecord edited) =>
        (current.Description ?? string.Empty) == (edited.Description ?? string.Empty)
        && current.TakenAt == edited.TakenAt && (current.CameraModel ?? string.Empty) == (edited.CameraModel ?? string.Empty)
        && current.Latitude == edited.Latitude && current.Longitude == edited.Longitude && current.ColorMode == edited.ColorMode;

    /// <summary>
    /// Réapplique un fichier de travail humain. Rien n'est effacé ; une fiche déjà modifiée à la main dans la base
    /// n'est remplacée que si <paramref name="replaceConflicts"/> est vrai.
    /// </summary>
    public HumanWorkReport ApplyHumanWork(HumanWorkFile file, bool replaceConflicts = false)
    {
        var matches = MatchHumanWork(file.Photos);
        foreach (var name in file.Persons.Where(n => !string.IsNullOrWhiteSpace(n))) GetOrCreatePerson(name);
        foreach (var keyword in file.KeywordTree.Where(k => k.Path.Length > 0)) EnsureKeywordPath(keyword.Path);

        int applied = 0, conflicts = 0, pending = 0;
        foreach (var p in file.Photos)
        {
            if (!matches.TryGetValue(p.Ref, out var m)) continue;
            var (changed, conflict, waiting) = ApplyPhotoWork(m.Id, p, replaceConflicts);
            if (changed) applied++;
            if (conflict) conflicts++;
            pending += waiting;
        }

        foreach (var s in file.Series)
        {
            var ids = s.Photos.Where(matches.ContainsKey).Select(r => matches[r].Id).ToList();
            if (FindSeries(s.Name) is { } existing) AddToSeries(existing.Id, ids);
            else CreateSeries(s.Name, ids, s.Note);
        }

        var state = LoadKeywordState(null);
        foreach (var alias in file.KeywordAliases.Where(a => !string.IsNullOrWhiteSpace(a.Alias) && !state.Aliases.ContainsKey(a.Alias)))
        {
            long? target = alias.Target is { Length: > 0 } path ? EnsureKeywordPath(path) : null;
            Execute("INSERT OR IGNORE INTO keyword_aliases (alias, keyword_id) VALUES ($a, $k);", null,
                ("$a", alias.Alias), ("$k", (object?)target ?? DBNull.Value));
        }

        var collections = GetCollections().Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var c in file.Collections.Where(c => !collections.Contains(c.Name)))
        {
            SaveCollection(c.Name, c.Query, c.NaturalLanguage, c.Precision, Locations.LocationFilter.Deserialize(c.Locations),
                Core.Search.TechnicalFilter.Deserialize(c.Technical));
        }
        if (file.Exclusions.Count > 0) AddExclusions(file.Exclusions);
        var queries = GetSavedQueries().Select(q => FoldText(q.Name)).ToHashSet(StringComparer.Ordinal);
        foreach (var q in file.SavedQueries.Where(q => !queries.Contains(FoldText(q.Name))))
        {
            TrySaveQuery(q.Name, q.Query); // revérifiée comme si elle était tapée : une requête refusée est ignorée
        }

        return Report(file, matches) with { Applied = applied, Conflicts = conflicts, PendingFaces = pending };
    }

    /// <summary>Réapplique le travail fait sur une photo. Renvoie s'il a changé quelque chose, s'il y avait un conflit,
    /// et le nombre de noms de visages mis en attente.</summary>
    internal (bool Changed, bool Conflict, int Pending) ApplyPhotoWork(long id, HumanWorkPhoto work, bool replaceConflicts)
    {
        if (GetById(id) is not { } current) return (false, false, 0);
        bool changed = false, conflict = false;
        var pending = 0;

        if (work.Edited is { } e)
        {
            var differs = !SameRecord(current, e);
            if (current.UserEdited && differs) conflict = true;
            if (differs && (!current.UserEdited || replaceConflicts))
            {
                UpdateByUser(id, e.Description, e.TakenAt, e.CameraModel, e.Latitude, e.Longitude, e.ColorMode);
                changed = true;
            }
        }

        if (work.Elements is { } elements)
        {
            var now = GetElements(id);
            var text = Content.PhotoElements.Format(now.Groups);
            if (text != elements && (!now.UserEdited || replaceConflicts))
            {
                SetElementsByUser(id, Content.PhotoElements.Parse(elements));
                changed = true;
            }
        }

        if (Core.Nature.Natures.FromId(work.Nature) is { } chosen)
        {
            var now = GetNature(id);
            if (now.UserEdited && now.Nature != chosen) conflict = true;
            if ((!now.UserEdited || replaceConflicts) && !(now.UserEdited && now.Nature == chosen))
            {
                SetNatureByUser(id, chosen);
                changed = true;
            }
        }

        if (work.Annotations is { Count: > 0 } annotations)
        {
            var existing = GetAnnotations(id).Select(a => (a.Title, a.Content)).ToHashSet();
            foreach (var a in annotations.Where(a => !existing.Contains((a.Title, a.Content))))
            {
                AddAnnotation(id, a.Title, a.Prompt, a.Content, a.Model);
                changed = true;
            }
        }

        if (work.Faces is { Count: > 0 } faces)
        {
            var (assigned, waiting) = ApplyFaces(id, faces, replaceConflicts);
            changed |= assigned > 0 || waiting > 0;
            pending += waiting;
        }

        if (work.Keywords is { Count: > 0 } keywords)
        {
            foreach (var path in keywords.Where(k => k.Length > 0))
            {
                if (AddKeywordToPhotos(EnsureKeywordPath(path), [id]) > 0) changed = true;
            }
        }

        if (work.Prints is { Count: > 0 } prints)
        {
            var existing = GetPrintRecords(id).Select(PrintKey).ToHashSet();
            foreach (var print in prints.Where(p => !existing.Contains(PrintKey(p))))
            {
                SavePrintRecord(print with { Id = 0, PhotoId = id });
                changed = true;
            }
        }

        if (work.PublishTexts is { Count: > 0 } texts)
        {
            var existing = GetPublishTexts(id).ToDictionary(t => (t.Kind, t.Language), t => t.Text);
            foreach (var t in texts.Where(t => t.Kind is not null && Publishing.PublishKinds.All.Contains(t.Kind)))
            {
                if (existing.TryGetValue((t.Kind!, t.Language), out var now) && (now == t.Text || !replaceConflicts)) continue;
                SavePublishText(id, t.Kind!, t.Language, t.Text, t.Model);
                changed = true;
            }
        }

        if (work.Translations is { Count: > 0 } translations)
        {
            var existing = GetTranslations(id).ToDictionary(t => t.Language, t => t);
            foreach (var t in translations)
            {
                if (existing.TryGetValue(t.Language, out var now) && (now.Text == t.Text || (now.UserEdited && !replaceConflicts))) continue;
                SaveTranslation(id, t.Language, t.Text, now?.SourceHash ?? string.Empty, t.Model, userEdited: true);
                changed = true;
            }
        }
        return (changed, conflict, pending);
    }

    private static string PrintKey(Sales.PrintRecord p) =>
        string.Join("|", (int)p.Kind, p.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty, p.Format, p.Support,
            p.EditionNumber, p.EditionSize, p.Quantity, p.Price?.ToString(CultureInfo.InvariantCulture) ?? string.Empty, p.Currency, p.Client,
            p.Place, p.Note);

    /// <summary>
    /// Pose les noms (ou « ignoré ») sur les visages détectés qui recouvrent ceux du fichier. Si les visages de la photo
    /// n'ont pas encore été cherchés, les noms attendent : ils seront posés à la détection (<see cref="ReplaceFaces"/>).
    /// </summary>
    private (int Assigned, int Pending) ApplyFaces(long photoId, IReadOnlyList<HumanWorkFace> faces, bool replace)
    {
        if (!HasFaceAnalysis(photoId))
        {
            var existing = new HashSet<(float, float, float, float)>();
            using (var cmd = _connection.CreateCommand())
            {
                cmd.CommandText = "SELECT x, y, w, h FROM pending_faces WHERE photo_id = $p;";
                cmd.Parameters.AddWithValue("$p", photoId);
                using var r = cmd.ExecuteReader();
                while (r.Read()) existing.Add((r.GetFloat(0), r.GetFloat(1), r.GetFloat(2), r.GetFloat(3)));
            }
            var added = 0;
            foreach (var f in faces.Where(f => !existing.Contains((f.X, f.Y, f.W, f.H))))
            {
                Execute("INSERT INTO pending_faces (photo_id, x, y, w, h, person, ignored) VALUES ($p, $x, $y, $w, $h, $n, $i);", null,
                    ("$p", photoId), ("$x", f.X), ("$y", f.Y), ("$w", f.W), ("$h", f.H), ("$n", (object?)f.Person ?? DBNull.Value), ("$i", f.Ignored ? 1 : 0));
                added++;
            }
            return (0, added);
        }
        var assigned = 0;
        var detected = GetFacesOfPhoto(photoId).ToList();
        foreach (var f in faces)
        {
            var best = detected
                .Select(d => (Face: d, Overlap: Faces.FaceClustering.Overlap(d.X, d.Y, d.Width, d.Height, f.X, f.Y, f.W, f.H)))
                .Where(d => d.Overlap >= 0.5f).OrderByDescending(d => d.Overlap).Select(d => d.Face).FirstOrDefault();
            if (best is null) continue;
            if (f.Person is { Length: > 0 } name)
            {
                var person = GetOrCreatePerson(name);
                if (best.PersonId == person || (best.PersonId is not null && !replace)) continue;
                AssignFaces([best.Id], person);
                assigned++;
            }
            else if (f.Ignored && !best.Ignored && best.PersonId is null)
            {
                IgnoreFaces([best.Id]);
                assigned++;
            }
        }
        return (assigned, 0);
    }

    /// <summary>Après une détection de visages : pose les noms qui attendaient (réapplication du travail humain).</summary>
    private void ApplyPendingFaces(long photoId)
    {
        var pending = new List<HumanWorkFace>();
        using (var cmd = _connection.CreateCommand())
        {
            cmd.CommandText = "SELECT x, y, w, h, person, ignored FROM pending_faces WHERE photo_id = $p;";
            cmd.Parameters.AddWithValue("$p", photoId);
            using var r = cmd.ExecuteReader();
            while (r.Read()) pending.Add(new HumanWorkFace(r.GetFloat(0), r.GetFloat(1), r.GetFloat(2), r.GetFloat(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetInt64(5) != 0));
        }
        if (pending.Count == 0) return;
        ApplyFaces(photoId, pending, replace: false);
        Execute("DELETE FROM pending_faces WHERE photo_id = $p;", null, ("$p", photoId));
    }

    /// <summary>Mot-clé de ce chemin dans le thésaurus, créé (et rangé) si besoin.</summary>
    public long EnsureKeywordPath(IReadOnlyList<string> path)
    {
        long? parent = null;
        foreach (var name in path.Where(n => !string.IsNullOrWhiteSpace(n)))
        {
            parent = CreateKeyword(name, parent);
        }
        return parent ?? throw new ArgumentException(Localization.L.T("Donnez un nom au mot-clé."));
    }
}
