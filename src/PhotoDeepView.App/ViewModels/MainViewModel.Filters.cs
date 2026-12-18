using System.Collections.ObjectModel;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Search.Filters;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>2.7 : langage de filtres (« ? objectif:85mm et iso&gt;=3200 | texte ») et requêtes enregistrées.</summary>
public partial class MainViewModel
{
    /// <summary>Requêtes enregistrées (« Mes requêtes »).</summary>
    public ObservableCollection<SavedQuery> SavedQueries { get; } = [];

    public bool HasSavedQueries => SavedQueries.Count > 0;

    /// <summary>Vrai si la saisie est une requête de filtres.</summary>
    public bool IsFilterQuery => FilterQuery.IsFilter(SearchText);

    /// <summary>Vérifie la requête pendant la frappe : l'erreur s'affiche sous le champ, rien n'est exécuté.</summary>
    private void ValidateFilterWhileTyping(string text)
    {
        if (!FilterQuery.IsFilter(text) || text.Trim().Length <= 1)
        {
            if (_filterWarning) SearchWarning = string.Empty;
            _filterWarning = false;
            return;
        }
        _filterWarning = true;
        if (FilterQuery.TryParse(text, out _, out var error))
        {
            SearchWarning = string.Empty;
            return;
        }
        // Le mot en cours de frappe n'est pas encore une erreur : l'auto-complétion est là pour l'aider.
        var lastWord = text.TrimEnd().Length == text.Length ? text.LastIndexOfAny([' ', '(', '\t']) + 1 : text.Length;
        SearchWarning = error!.Position >= lastWord ? string.Empty : FilterErrorText(text, error);
    }

    private bool _filterWarning;

    private static string FilterErrorText(string text, FilterSyntaxException error)
    {
        var at = Math.Clamp(error.Position, 0, text.Length);
        var near = text[at..].Trim();
        if (near.Length > 15) near = near[..15] + "…";
        return near.Length == 0 ? error.Message : L.F("{0} (près de « {1} »)", error.Message, near);
    }

    /// <summary>Exécute une requête de filtres, puis, s'il y a du texte après « | », la recherche habituelle parmi ces photos.</summary>
    private async Task FilterSearchAsync()
    {
        var text = SearchText;
        if (!FilterQuery.TryParse(text, out var query, out var error))
        {
            SearchWarning = FilterErrorText(text, error!);
            Status = L.T("Requête refusée : corrigez-la, rien n'a été exécuté.");
            return;
        }
        if (!File.Exists(DatabasePath)) return;
        SearchWarning = string.Empty;
        _filterWarning = false;
        var path = DatabasePath;
        var technical = ActiveAdvancedFilter;
        FilterResult result;
        IReadOnlySet<long>? textIds = null;
        try
        {
            Status = L.T("Recherche…");
            (result, textIds) = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                var found = db.RunFilter(query!);
                IReadOnlySet<long>? onlyText = null;
                if (technical is not null) onlyText = db.IdsMatching(technical);
                return (found, onlyText);
            });
        }
        catch (FilterTimeoutException ex)
        {
            SearchWarning = ex.Message;
            Status = ex.Message;
            return;
        }
        var ids = result.Ids.Where(id => textIds is null || textIds.Contains(id)).ToList();
        var display = query!.ToDisplay();
        if (query.Text.Length > 0 && NaturalLanguageSearch && SemanticSearchAvailable)
        {
            await NaturalLanguageSearchAsync(query.Text, ids.ToHashSet());
            return;
        }
        if (query.Text.Length > 0)
        {
            using var db = new PhotoDatabase(path);
            var matching = db.Search(query.Text, int.MaxValue, tech: technical).Select(p => p.Id).ToHashSet();
            ids = ids.Where(matching.Contains).ToList();
        }
        var shown = ids.Take(PhotoDatabase.SearchLimit).ToList();
        ShowPhotos(shown, display);
        if (ids.Count > shown.Count || result.Truncated)
        {
            SearchSummary = L.F("{0} photos affichées sur {1} : précisez la requête.", shown.Count, result.Truncated ? L.F("plus de {0}", ids.Count) : ids.Count.ToString(System.Globalization.CultureInfo.CurrentCulture));
        }
        Status = L.F("{0} photo(s) : {1}", ids.Count, display);
    }

    /// <summary>Propositions d'auto-complétion pour la saisie, au curseur.</summary>
    public IReadOnlyList<FilterSuggestion> GetFilterSuggestions(string text, int caret)
    {
        if (!FilterQuery.IsFilter(text)) return [];
        return FilterSuggester.Suggest(text, caret, KnownFilterValues);
    }

    private readonly Dictionary<string, IReadOnlyList<string>> _filterValues = [];
    private DateTime _filterValuesAt;

    private IReadOnlyList<string> KnownFilterValues(string fieldId)
    {
        if (DateTime.UtcNow - _filterValuesAt > TimeSpan.FromSeconds(30))
        {
            _filterValues.Clear();
            _filterValuesAt = DateTime.UtcNow;
        }
        if (_filterValues.TryGetValue(fieldId, out var cached)) return cached;
        IReadOnlyList<string> values = [];
        try
        {
            if (fieldId == "folder")
            {
                values = Settings.EffectivePhotoFolders.Select(f => f.Path).ToList();
            }
            else if (File.Exists(DatabasePath))
            {
                using var db = new PhotoDatabase(DatabasePath);
                values = db.GetFilterValues(fieldId);
            }
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
        }
        return _filterValues[fieldId] = values;
    }

    private void LoadSavedQueries()
    {
        SavedQueries.Clear();
        if (File.Exists(DatabasePath))
        {
            using var db = new PhotoDatabase(DatabasePath);
            foreach (var q in db.GetSavedQueries()) SavedQueries.Add(q);
        }
        OnPropertyChanged(nameof(HasSavedQueries));
    }

    /// <summary>Enregistre la requête affichée sous un nom. Renvoie un message d'erreur, ou null si c'est fait.</summary>
    public string? SaveCurrentQuery(string name)
    {
        try
        {
            using (var db = new PhotoDatabase(DatabasePath)) db.SaveQuery(name, SearchText);
        }
        catch (FilterSyntaxException ex)
        {
            return FilterErrorText(SearchText, ex);
        }
        catch (ArgumentException ex)
        {
            return ex.Message;
        }
        LoadSavedQueries();
        Status = L.F("Requête « {0} » enregistrée.", name.Trim());
        return null;
    }

    /// <summary>Affiche une requête enregistrée dans la langue de l'interface et l'exécute.</summary>
    public async Task RunSavedQueryAsync(SavedQuery query)
    {
        _typingCts?.Cancel();
        _suppressLiveSearch = true;
        SearchText = query.Display;
        _suppressLiveSearch = false;
        await SearchAsync();
    }

    public void DeleteSavedQuery(SavedQuery query)
    {
        using (var db = new PhotoDatabase(DatabasePath)) db.DeleteSavedQuery(query.Id);
        LoadSavedQueries();
        Status = L.F("Requête « {0} » supprimée.", query.Name);
    }

    /// <summary>Fait d'une requête enregistrée une collection intelligente du même nom.</summary>
    public void SavedQueryToCollection(SavedQuery query)
    {
        using (var db = new PhotoDatabase(DatabasePath)) db.SaveCollection(query.Name, query.Query, false, SearchPrecisionLevel);
        LoadCollections();
        Status = L.F("Collection « {0} » créée à partir de la requête.", query.Name);
    }

    /// <summary>Ajoute une requête enregistrée à la fin des priorités de la description par l'IA.</summary>
    public void SavedQueryToPriority(SavedQuery query)
    {
        var queue = Settings.DescriptionPriority.DeepCopy();
        var rules = queue.Rules.ToList();
        rules.Add(new PriorityRule { Name = query.Name, Query = query.Query });
        SaveDescriptionPriority(queue with { Rules = rules }, enabled: true);
        Status = L.F("Critère de priorité « {0} » ajouté à la fin de la file.", query.Name);
    }
}
