using PhotoDeepView.Core.Nature;
using PhotoDeepView.Core.Localization;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PhotoDeepView.App.Resources;
using PhotoDeepView.Core.Content;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Publishing;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Fiche d'une photo : champs modifiables, métadonnées, catalogues Lightroom, réponses enregistrées.</summary>
public partial class PhotoDetailViewModel(Func<string> databasePath) : ViewModelBase
{
    private static readonly MagickImagePreparer ThumbnailPreparer = new(maxLongSide: 640);
    private long _photoId;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPhoto))]
    public partial PhotoRecord? Photo { get; private set; }

    public bool HasPhoto => Photo is not null;

    [ObservableProperty] public partial Bitmap? Thumbnail { get; private set; }
    [ObservableProperty] public partial string Description { get; set; } = string.Empty;
    [ObservableProperty] public partial string TakenAt { get; set; } = string.Empty;
    [ObservableProperty] public partial string CameraModel { get; set; } = string.Empty;
    [ObservableProperty] public partial string Latitude { get; set; } = string.Empty;
    [ObservableProperty] public partial string Longitude { get; set; } = string.Empty;
    [ObservableProperty] public partial string Message { get; set; } = string.Empty;
    [ObservableProperty] public partial ColorModeOption ColorMode { get; set; } = ColorModeOption.All[0];

    public IReadOnlyList<ColorModeOption> ColorModes => ColorModeOption.All;

    /// <summary>Nature de l'image (2.10) : « Automatique » suit les indices, un autre choix est protégé.</summary>
    [ObservableProperty] public partial NatureOption Nature { get; set; } = NatureOption.All[0];

    /// <summary>Choix de la liste ; le premier, « Automatique », dit ce qui a été détecté (2.10.2).</summary>
    [ObservableProperty] public partial IReadOnlyList<NatureOption> Natures { get; private set; } = NatureOption.All;

    /// <summary>Nature retenue, sa confiance et sa raison.</summary>
    [ObservableProperty] public partial string NatureSummary { get; private set; } = string.Empty;

    /// <summary>Pastille en tête de fiche (vide si la nature n'est pas connue).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNatureBadge))]
    public partial string NatureBadge { get; private set; } = string.Empty;

    public bool HasNatureBadge => NatureBadge.Length > 0;

    private NatureOption _loadedNature = NatureOption.All[0];

    /// <summary>Relit la nature (après le classement des photos déjà indexées, fait en arrière-plan au démarrage).</summary>
    public void ReloadNature()
    {
        if (Photo is null) return;
        using var db = new PhotoDatabase(databasePath());
        LoadNature(db);
    }

    private void LoadNature(PhotoDatabase db)
    {
        var info = db.GetNature(_photoId);
        var options = NatureOption.WithDetected(info.UserEdited ? null : info.Nature);
        Natures = options;
        Nature = _loadedNature = info.UserEdited ? options.First(o => o.Value == info.Nature) : options[0];
        NatureSummary = Core.Nature.Natures.Describe(info);
        NatureBadge = info.Nature == ImageNature.Unknown ? string.Empty : info.Nature.Label();
    }

    /// <summary>Modèle et date de la description rédigée par l'IA (vide si aucune).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDescriptionOrigin))]
    public partial string DescriptionOrigin { get; private set; } = string.Empty;

    /// <summary>Consigne envoyée au modèle pour la description.</summary>
    [ObservableProperty] public partial string DescriptionPromptText { get; private set; } = string.Empty;

    [ObservableProperty] public partial bool DescriptionEditedByUser { get; private set; }

    public bool HasDescriptionOrigin => DescriptionOrigin.Length > 0;

    /// <summary>Inventaire des éléments visibles (analyse détaillée), une ligne par catégorie : « Corps : visage, mains ».</summary>
    [ObservableProperty] public partial string Elements { get; set; } = string.Empty;

    /// <summary>Modèle et date de l'analyse détaillée, et mention « corrigé à la main » (vide si jamais analysé).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasElementsOrigin))]
    public partial string ElementsOrigin { get; private set; } = string.Empty;

    public bool HasElementsOrigin => ElementsOrigin.Length > 0;

    /// <summary>Personnes reconnues sur la photo (noms donnés dans la fenêtre Personnes).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPeople))]
    public partial string People { get; private set; } = string.Empty;

    public bool HasPeople => People.Length > 0;

    /// <summary>Mots-clés du thésaurus, avec leur hiérarchie (« Lieux › Suisse › Lavaux »).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasKeywords))]
    public partial string Keywords { get; private set; } = string.Empty;

    public bool HasKeywords => Keywords.Length > 0;

    /// <summary>Couleurs dominantes de la photo (pastilles de la fiche).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasColors))]
    public partial IReadOnlyList<ColorSwatch> Colors { get; private set; } = [];

    public bool HasColors => Colors.Count > 0;

    // Textes de publication (langue choisie pour les textes de publication), modifiables, enregistrés avec la fiche.
    [ObservableProperty] public partial string PublishCaption { get; set; } = string.Empty;
    [ObservableProperty] public partial string PublishSocial { get; set; } = string.Empty;
    [ObservableProperty] public partial string PublishAlt { get; set; } = string.Empty;
    [ObservableProperty] public partial string PublishInfo { get; private set; } = string.Empty;
    [ObservableProperty] public partial bool IsWritingPublish { get; private set; }
    private PublishDraft _loadedPublish = new(string.Empty, string.Empty, string.Empty);
    private string? _publishModel;

    // Tirages et ventes : résumé dans la fiche, gestion dans une fenêtre.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPrints))]
    public partial IReadOnlyList<string> PrintLines { get; private set; } = [];

    public bool HasPrints => PrintLines.Count > 0;

    public void ReloadPrints()
    {
        if (Photo is null) return;
        using var db = new PhotoDatabase(databasePath());
        LoadPrints(db);
    }

    private void LoadPrints(PhotoDatabase db)
    {
        var culture = CultureInfo.GetCultureInfo(L.Language);
        var records = db.GetPrintRecords(_photoId);
        PrintLines = [.. records.Select(r => r.Summary(culture)), .. Core.Sales.EditionCheck.Warnings(records).Select(w => "⚠ " + w)];
    }

    // Description dans une autre langue : traduction proposée par le modèle, modifiable, enregistrée avec la fiche.
    public IReadOnlyList<LanguageOption> TranslationLanguages => SettingsViewModel.TextLanguages;
    [ObservableProperty] public partial LanguageOption? TranslationLanguage { get; set; }
    [ObservableProperty] public partial string TranslationText { get; set; } = string.Empty;
    [ObservableProperty] public partial string TranslationInfo { get; private set; } = string.Empty;
    [ObservableProperty] public partial bool IsTranslating { get; private set; }
    private string _loadedTranslation = string.Empty;
    private string? _translationModel;
    private string _translationHash = string.Empty;

    /// <summary>Traduction par le modèle (réglée par la fenêtre principale).</summary>
    public Func<long, string, CancellationToken, Task<(string Text, string SourceHash)>>? TranslateDescription { get; set; }

    partial void OnTranslationLanguageChanged(LanguageOption? value) => ReloadTranslation();

    public void ReloadTranslation()
    {
        TranslationText = _loadedTranslation = string.Empty;
        TranslationInfo = string.Empty;
        _translationModel = null;
        _translationHash = string.Empty;
        if (Photo is null || TranslationLanguage is not { } language) return;
        using var db = new PhotoDatabase(databasePath());
        var translation = db.GetTranslations(_photoId).FirstOrDefault(t => t.Language == language.Code);
        if (translation is null)
        {
            TranslationInfo = L.T("Pas encore de traduction dans cette langue.");
            return;
        }
        TranslationText = _loadedTranslation = translation.Text;
        _translationModel = translation.Model;
        _translationHash = translation.SourceHash;
        var upToDate = translation.SourceHash == Core.Translation.DescriptionTranslator.Hash(Photo.Description);
        TranslationInfo = (translation.UserEdited ? L.T("Traduction corrigée à la main.") : translation.Model is { } m ? L.F("Traduite par {0}.", m) : string.Empty)
            + (upToDate ? string.Empty : " " + L.T("La description a changé depuis : traduisez-la à nouveau si besoin."));
    }

    [RelayCommand]
    private async Task TranslateAsync()
    {
        if (Photo is null || TranslateDescription is null || TranslationLanguage is not { } language || IsTranslating) return;
        var id = _photoId;
        IsTranslating = true;
        TranslationInfo = L.F("Le modèle {0} traduit la description…", ModelName() ?? string.Empty);
        try
        {
            var (text, hash) = await TranslateDescription(id, language.Code, CancellationToken.None);
            if (id != _photoId || TranslationLanguage?.Code != language.Code) return;
            TranslationText = text;
            _translationModel = ModelName();
            _translationHash = hash;
            _loadedTranslation = string.Empty; // à enregistrer
            _translationFromModel = text;
            TranslationInfo = L.T("Traduction proposée, pas encore enregistrée : relisez-la, puis « Enregistrer la fiche ».");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            if (id == _photoId) TranslationInfo = Errors.Show(ex);
        }
        finally
        {
            IsTranslating = false;
        }
    }

    private string? _translationFromModel;

    private void SaveTranslation(PhotoDatabase db)
    {
        if (TranslationLanguage is not { } language || TranslationText.Trim() == _loadedTranslation.Trim()) return;
        var text = TranslationText.Trim();
        var edited = _translationFromModel is null || text != _translationFromModel.Trim();
        var hash = edited || _translationHash.Length == 0 ? Core.Translation.DescriptionTranslator.Hash(Photo?.Description) : _translationHash;
        db.SaveTranslation(_photoId, language.Code, text, hash, edited ? null : _translationModel, edited);
        _translationFromModel = null;
    }

    /// <summary>Langue des textes de publication (réglée par la fenêtre principale).</summary>
    public Func<string> PublishLanguage { get; set; } = () => "fr";

    /// <summary>Rédaction des textes par le modèle (réglée par la fenêtre principale).</summary>
    public Func<long, CancellationToken, Task<PublishDraft>>? WritePublishTexts { get; set; }

    /// <summary>Nom du modèle vision utilisé (réglé par la fenêtre principale).</summary>
    public Func<string?> ModelName { get; set; } = () => null;

    public string PublishLanguageLabel =>
        L.F("Langue : {0}", SettingsViewModel.TextLanguages.FirstOrDefault(l => l.Code == PublishLanguage())?.Name ?? PublishLanguage());

    private void LoadPublishTexts(PhotoDatabase db)
    {
        var language = PublishLanguage();
        var saved = db.GetPublishTexts(_photoId).Where(t => t.Language == language).ToList();
        string Get(string kind) => saved.FirstOrDefault(t => t.Kind == kind)?.Text ?? string.Empty;
        _loadedPublish = new PublishDraft(Get(PublishKinds.Caption), Get(PublishKinds.Social), Get(PublishKinds.AltText));
        _publishModel = saved.Select(t => t.Model).FirstOrDefault(m => m is not null);
        PublishCaption = _loadedPublish.Caption;
        PublishSocial = _loadedPublish.Social;
        PublishAlt = _loadedPublish.AltText;
        PublishInfo = saved.Count == 0 ? L.T("Aucun texte enregistré dans cette langue.") : string.Empty;
        OnPropertyChanged(nameof(PublishLanguageLabel));
    }

    /// <summary>Le modèle propose les trois textes ; ils ne sont enregistrés qu'avec « Enregistrer la fiche ».</summary>
    [RelayCommand]
    private async Task WritePublishAsync()
    {
        if (Photo is null || WritePublishTexts is null || IsWritingPublish) return;
        var id = _photoId;
        IsWritingPublish = true;
        PublishInfo = L.F("Le modèle {0} rédige les textes…", ModelName() ?? string.Empty);
        try
        {
            var draft = await WritePublishTexts(id, CancellationToken.None);
            if (id != _photoId) return;
            PublishCaption = draft.Caption;
            PublishSocial = draft.Social;
            PublishAlt = draft.AltText;
            _publishModel = ModelName();
            PublishInfo = L.T("Textes proposés, pas encore enregistrés : relisez-les, puis « Enregistrer la fiche ».");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            if (id == _photoId) PublishInfo = Errors.Show(ex);
        }
        finally
        {
            IsWritingPublish = false;
        }
    }

    /// <summary>Enregistre les textes de publication s'ils ont changé (un texte vidé est effacé).</summary>
    private void SavePublishTexts(PhotoDatabase db)
    {
        var current = new PublishDraft(PublishCaption.Trim(), PublishSocial.Trim(), PublishingTextWriter.CleanAltIfTooLong(PublishAlt.Trim()));
        if (current == _loadedPublish) return;
        foreach (var kind in PublishKinds.All)
        {
            if (current.Get(kind) != _loadedPublish.Get(kind)) db.SavePublishText(_photoId, kind, PublishLanguage(), current.Get(kind), _publishModel);
        }
        LoadPublishTexts(db);
    }

    private string _loadedElements = string.Empty;

    private List<MetadataEntry> _allMetadata = [];

    /// <summary>Métadonnées affichées, après filtre et tri.</summary>
    public ObservableCollection<MetadataEntry> Metadata { get; } = [];

    /// <summary>Choix du filtre par groupe ; le premier élément signifie « tous les groupes ».</summary>
    public ObservableCollection<string> MetadataGroups { get; } = [Strings.MetadataAllGroups];

    [ObservableProperty] public partial string MetadataFilter { get; set; } = string.Empty;
    [ObservableProperty] public partial string? SelectedMetadataGroup { get; set; } = Strings.MetadataAllGroups;
    [ObservableProperty] public partial MetadataSortColumn MetadataSort { get; private set; } = MetadataSortColumn.Directory;
    [ObservableProperty] public partial bool MetadataSortDescending { get; private set; }
    [ObservableProperty] public partial string MetadataCount { get; private set; } = string.Empty;

    public string GroupHeader => SortHeader(Strings.MetadataColGroup, MetadataSortColumn.Directory);
    public string TagHeader => SortHeader(Strings.MetadataColTag, MetadataSortColumn.Tag);
    public string ValueHeader => SortHeader(Strings.MetadataColValue, MetadataSortColumn.Value);

    partial void OnMetadataFilterChanged(string value) => ApplyMetadataView();
    partial void OnSelectedMetadataGroupChanged(string? value) => ApplyMetadataView();

    /// <summary>Clic sur un en-tête : trie sur cette colonne, ou inverse le sens si elle est déjà active.</summary>
    [RelayCommand]
    private void SortMetadata(string column)
    {
        var col = Enum.Parse<MetadataSortColumn>(column);
        if (col == MetadataSort)
        {
            MetadataSortDescending = !MetadataSortDescending;
        }
        else
        {
            MetadataSort = col;
            MetadataSortDescending = false;
        }
        OnPropertyChanged(nameof(GroupHeader));
        OnPropertyChanged(nameof(TagHeader));
        OnPropertyChanged(nameof(ValueHeader));
        ApplyMetadataView();
    }

    [RelayCommand]
    private void ClearMetadataFilter()
    {
        MetadataFilter = string.Empty;
        SelectedMetadataGroup = MetadataGroups[0];
    }

    private string SortHeader(string label, MetadataSortColumn column) =>
        column != MetadataSort ? label : label + (MetadataSortDescending ? " ▼" : " ▲");

    private void SetMetadata(IEnumerable<MetadataEntry> entries)
    {
        _allMetadata = entries.ToList();
        var previous = SelectedMetadataGroup;
        MetadataGroups.Clear();
        MetadataGroups.Add(Strings.MetadataAllGroups);
        foreach (var g in MetadataQuery.Groups(_allMetadata)) MetadataGroups.Add(g);
        // Garde le groupe choisi d'une photo à l'autre s'il existe encore.
        SelectedMetadataGroup = previous is not null && MetadataGroups.Contains(previous) ? previous : MetadataGroups[0];
        ApplyMetadataView();
    }

    private void ApplyMetadataView()
    {
        var group = SelectedMetadataGroup == Strings.MetadataAllGroups ? null : SelectedMetadataGroup;
        var view = MetadataQuery.Apply(_allMetadata, MetadataFilter, group, MetadataSort, MetadataSortDescending);
        Metadata.Clear();
        foreach (var m in view) Metadata.Add(m);
        MetadataCount = string.Format(CultureInfo.CurrentCulture, Strings.MetadataCount, view.Count, _allMetadata.Count);
    }
    public ObservableCollection<LightroomReference> LightroomRefs { get; } = [];
    public ObservableCollection<AnnotationViewModel> Annotations { get; } = [];

    public async Task LoadAsync(long? photoId)
    {
        SetMetadata([]);
        LightroomRefs.Clear();
        Annotations.Clear();
        Thumbnail = null;
        Message = string.Empty;
        Photo = null;
        DescriptionOrigin = string.Empty;
        DescriptionPromptText = string.Empty;
        DescriptionEditedByUser = false;
        Elements = _loadedElements = string.Empty;
        NatureSummary = NatureBadge = string.Empty;
        Nature = _loadedNature = NatureOption.All[0];
        ElementsOrigin = string.Empty;
        People = string.Empty;
        Keywords = string.Empty;
        Colors = [];
        PublishCaption = PublishSocial = PublishAlt = PublishInfo = string.Empty;
        PrintLines = [];
        ClearWeb();
        _translationFromModel = null;
        _loadedPublish = new PublishDraft(string.Empty, string.Empty, string.Empty);
        if (photoId is null)
        {
            return;
        }

        _photoId = photoId.Value;
        using (var db = new PhotoDatabase(databasePath()))
        {
            Photo = db.GetById(_photoId);
            if (Photo is null)
            {
                return;
            }
            Description = Photo.Description ?? string.Empty;
            TakenAt = Photo.TakenAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;
            CameraModel = Photo.CameraModel ?? string.Empty;
            Latitude = Photo.Latitude?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            Longitude = Photo.Longitude?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            ColorMode = ColorModeOption.For(Photo.ColorMode);
            if (Photo.DescriptionModel is not null)
            {
                DescriptionOrigin = AiOrigin.Format(Photo.DescriptionModel, Photo.DescribedUtc);
                DescriptionPromptText = Photo.DescriptionPrompt ?? Strings.PromptNotRecorded;
                DescriptionEditedByUser = Photo.UserEdited;
            }
            LoadElements(db);
            LoadNature(db);
            LoadPublishTexts(db);
            LoadPrints(db);
            LoadWeb(db);
            LoadPeople(db);
            Keywords = string.Join(", ", db.GetKeywordPathsOfPhoto(_photoId));
            Colors = db.GetDominantColors(_photoId).Select(c => new ColorSwatch(c.Hex, $"{c.Hex} · {Math.Round(c.Share * 100):0} %")).ToList();
            SetMetadata(db.GetMetadata(_photoId));
            foreach (var r in db.GetLightroomRefs(_photoId)) LightroomRefs.Add(r);
            ReloadAnnotations(db);
        }
        ReloadTranslation();

        var path = Photo.Path;
        if (!File.Exists(path))
        {
            // Disque débranché ou fichier déplacé : la fiche reste consultable, avec l'image gardée en cache.
            var cached = OfflineImages.FindCached(Photo);
            if (cached is not null) Thumbnail = new Bitmap(new MemoryStream(cached));
            Message = OfflineImages.Explain(Photo, cached is not null);
            return;
        }
        try
        {
            var image = await ThumbnailPreparer.PrepareAsync(path);
            if (Photo?.Path == path)
            {
                Thumbnail = new Bitmap(new MemoryStream(image.Bytes));
            }
        }
        catch (Exception ex) when (ex is IOException or ImageMagick.MagickException or NotSupportedException)
        {
            Message = L.F("Aperçu indisponible : {0}", ex.Message);
        }
    }

    private void LoadPeople(PhotoDatabase db)
    {
        var names = db.GetPersonNamesOfPhoto(_photoId);
        var faces = db.GetFacesOfPhoto(_photoId).Count(f => !f.Ignored);
        var unnamed = faces - db.GetFacesOfPhoto(_photoId).Count(f => f.PersonId is not null);
        People = names.Count == 0
            ? (faces == 0 ? string.Empty : string.Format(CultureInfo.CurrentCulture, Strings.DetailFacesUnnamed, faces))
            : string.Join(", ", names) + (unnamed > 0 ? " " + string.Format(CultureInfo.CurrentCulture, Strings.DetailFacesMore, unnamed) : string.Empty);
    }

    /// <summary>Recharge la ligne « Personnes » (après un changement dans la fenêtre Personnes).</summary>
    public void ReloadPeople()
    {
        if (Photo is null) return;
        using var db = new PhotoDatabase(databasePath());
        LoadPeople(db);
    }

    private void LoadElements(PhotoDatabase db)
    {
        var elements = db.GetElements(_photoId);
        Elements = _loadedElements = PhotoElements.FormatForDisplay(elements.Groups);
        var origin = elements.AnalyzedUtc is null && elements.Model is null ? string.Empty : AiOrigin.Format(elements.Model, elements.AnalyzedUtc);
        ElementsOrigin = elements.UserEdited
            ? (origin.Length == 0 ? Strings.ElementsEditedByUser : origin + " — " + Strings.ElementsEditedByUser)
            : origin;
        if (elements.Error is not null)
        {
            ElementsOrigin = (ElementsOrigin.Length == 0 ? string.Empty : ElementsOrigin + " — ")
                + string.Format(Strings.ElementsAnalysisFailed, elements.Error);
        }
    }

    /// <summary>Recharge les réponses enregistrées (appelé aussi après un enregistrement depuis le chat).</summary>
    public void ReloadAnnotations()
    {
        if (Photo is null) return;
        using var db = new PhotoDatabase(databasePath());
        ReloadAnnotations(db);
    }

    private void ReloadAnnotations(PhotoDatabase db)
    {
        Annotations.Clear();
        foreach (var a in db.GetAnnotations(_photoId))
        {
            Annotations.Add(new AnnotationViewModel(a, SaveAnnotation, DeleteAnnotation));
        }
    }

    [RelayCommand]
    private void Save()
    {
        if (Photo is null) return;

        DateTimeOffset? taken = null;
        if (!string.IsNullOrWhiteSpace(TakenAt))
        {
            if (!DateTimeOffset.TryParse(TakenAt, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)
                && !DateTimeOffset.TryParse(TakenAt, CultureInfo.CurrentCulture, DateTimeStyles.AssumeUniversal, out t))
            {
                Message = L.T("Date non reconnue. Format attendu : 2024-07-14 18:30.");
                return;
            }
            taken = t;
        }

        if (!TryParseCoordinate(Latitude, -90, 90, out var lat) || !TryParseCoordinate(Longitude, -180, 180, out var lon))
        {
            Message = L.T("Coordonnées non valides (ex. 48.8566 et 2.3522).");
            return;
        }

        using var db = new PhotoDatabase(databasePath());
        db.UpdateByUser(_photoId, NullIfEmpty(Description), taken, NullIfEmpty(CameraModel), lat, lon, ColorMode.Mode);
        // Inventaire : enregistré seulement s'il a changé, pour qu'une fiche juste consultée reste « analysée par l'IA ».
        if (PhotoElements.FormatForDisplay(PhotoElements.Parse(Elements)) != _loadedElements)
        {
            db.SetElementsByUser(_photoId, PhotoElements.Parse(Elements));
        }
        LoadElements(db);
        if (Nature.Value != _loadedNature.Value) db.SetNatureByUser(_photoId, Nature.Value);
        LoadNature(db);
        SavePublishTexts(db);
        SaveTranslation(db);
        db.SyncKeywords([_photoId]); // la ligne « Mots-clés » a pu changer
        Keywords = string.Join(", ", db.GetKeywordPathsOfPhoto(_photoId));
        Photo = db.GetById(_photoId);
        ReloadTranslation();
        Message = L.T("Fiche enregistrée. Une réindexation ne remplacera pas vos modifications.");
    }

    private void SaveAnnotation(AnnotationViewModel a)
    {
        using var db = new PhotoDatabase(databasePath());
        db.UpdateAnnotation(a.Id, a.Title, a.Content);
        Message = L.F("« {0} » enregistré.", a.Title);
    }

    private void DeleteAnnotation(AnnotationViewModel a)
    {
        using var db = new PhotoDatabase(databasePath());
        db.DeleteAnnotation(a.Id);
        Annotations.Remove(a);
        Message = L.F("« {0} » supprimé.", a.Title);
    }

    internal static bool TryParseCoordinate(string text, double min, double max, out double? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            && v >= min && v <= max)
        {
            value = v;
            return true;
        }
        return false;
    }

    private static string? NullIfEmpty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/// <summary>Une réponse enregistrée, modifiable dans la fiche.</summary>
public partial class AnnotationViewModel(
    Annotation annotation,
    Action<AnnotationViewModel> save,
    Action<AnnotationViewModel> delete) : ViewModelBase
{
    public long Id { get; } = annotation.Id;
    public string Prompt { get; } = annotation.Prompt;
    public string Origin { get; } = AiOrigin.Format(annotation.Model, annotation.CreatedUtc);

    [ObservableProperty] public partial string Title { get; set; } = annotation.Title;
    [ObservableProperty] public partial string Content { get; set; } = annotation.Content;

    [RelayCommand] private void Save() => save(this);
    [RelayCommand] private void Delete() => delete(this);
}

/// <summary>Texte « modèle, le date » affiché pour ce qu'a rédigé l'IA.</summary>
public static class AiOrigin
{
    public static string Format(string? model, DateTimeOffset? whenUtc)
    {
        var name = string.IsNullOrWhiteSpace(model) ? Strings.UnknownModel : model;
        return whenUtc is null
            ? name
            : string.Format(CultureInfo.CurrentCulture, Strings.ModelAndDate, name,
                whenUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.CurrentCulture));
    }
}

/// <summary>Choix « Couleur / Noir et blanc / Monochrome viré » proposé dans la fiche.</summary>
public sealed record ColorModeOption(ColorMode Mode)
{
    public static IReadOnlyList<ColorModeOption> All { get; } =
        [new(Core.Models.ColorMode.Unknown), new(Core.Models.ColorMode.Color), new(Core.Models.ColorMode.BlackAndWhite), new(Core.Models.ColorMode.Toned)];

    public static ColorModeOption For(ColorMode mode) => All.First(o => o.Mode == mode);

    public string Label => Mode.ToFrench();

    public override string ToString() => Label;
}

/// <summary>Choix de la nature dans la fiche : « Automatique » (null) ou une nature choisie à la main.</summary>
public sealed record NatureOption(ImageNature? Value, ImageNature? Detected = null)
{
    public static IReadOnlyList<NatureOption> All { get; } = WithDetected(null);

    /// <summary>« Automatique (Photo) » en tête quand une nature a été détectée, puis chaque nature.</summary>
    public static IReadOnlyList<NatureOption> WithDetected(ImageNature? detected) =>
        [new(null, detected), .. Core.Nature.Natures.All.Select(n => new NatureOption(n))];

    public string Label => Value is { } n ? n.Label()
        : Detected is { } d && d != ImageNature.Unknown ? L.F("Automatique ({0})", d.Label())
        : L.T("Automatique");

    public override string ToString() => Label;
}

/// <summary>Une pastille de couleur dominante : sa couleur et son infobulle (code et part de l'image).</summary>
public sealed record ColorSwatch(string Hex, string Tip)
{
    public Avalonia.Media.IBrush Brush { get; } = Avalonia.Media.SolidColorBrush.Parse(Hex);
}
