using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Web;

namespace PhotoDeepView.App.ViewModels;

/// <summary>Un lien de la section « Web » de la fiche : une adresse à ouvrir dans le navigateur.</summary>
public sealed record WebLinkItem(string Label, string Url);

/// <summary>Section « Web » de la fiche (2.0) : image d'un site et son original, ou publications d'une photo de la bibliothèque.</summary>
public partial class PhotoDetailViewModel
{
    /// <summary>La photo est une image d'un site web indexé.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebSection))]
    public partial bool IsWebImage { get; private set; }

    /// <summary>La photo de la bibliothèque est publiée sur au moins un site indexé.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebSection))]
    public partial bool IsPublished { get; private set; }

    public bool HasWebSection => IsWebImage || IsPublished;

    /// <summary>Résumé : original retrouvé (et comment), ou nombre de publications.</summary>
    [ObservableProperty] public partial string WebSummary { get; private set; } = string.Empty;

    [ObservableProperty] public partial IReadOnlyList<WebLinkItem> WebLinks { get; private set; } = [];

    /// <summary>Original de l'image du web dans la bibliothèque (null : pas trouvé).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebOriginal))]
    public partial long? WebOriginalId { get; private set; }

    public bool HasWebOriginal => WebOriginalId is not null;

    /// <summary>Nombre d'originaux possibles gardés pour l'image du web (bouton « Originaux possibles »).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebCandidates), nameof(WebCandidatesLabel))]
    public partial int WebCandidateCount { get; private set; }

    public bool HasWebCandidates => WebCandidateCount > 0;

    public string WebCandidatesLabel => L.F("Originaux possibles ({0})", WebCandidateCount);

    /// <summary>Recherche de l'original en cours pour cette image (bouton désactivé, barre animée).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSearchWebOriginal))]
    public partial bool IsWebSearching { get; private set; }

    public bool CanSearchWebOriginal => !IsWebSearching;

    /// <summary>Avancement puis résultat de « Chercher l'original à nouveau », affiché dans la fiche.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWebSearchMessage))]
    public partial string WebSearchMessage { get; private set; } = string.Empty;

    public bool HasWebSearchMessage => WebSearchMessage.Length > 0;

    private long _webSearchFor;
    private bool _webSearching;
    private string _webSearchMessage = string.Empty;

    /// <summary>Met à jour l'état de la recherche d'original d'une image ; affiché seulement si cette image est dans la fiche.</summary>
    public void SetWebSearch(long webPhotoId, bool searching, string message)
    {
        _webSearchFor = webPhotoId;
        _webSearching = searching;
        _webSearchMessage = message;
        if (webPhotoId != _photoId) return;
        IsWebSearching = searching;
        WebSearchMessage = message;
    }

    /// <summary>Images du web dont cette photo est l'original.</summary>
    public IReadOnlyList<long> WebCopies { get; private set; } = [];

    public long PhotoId => _photoId;

    private void ClearWeb()
    {
        IsWebImage = IsPublished = false;
        WebSummary = string.Empty;
        WebLinks = [];
        WebOriginalId = null;
        WebCopies = [];
        WebCandidateCount = 0;
        IsWebSearching = false;
        WebSearchMessage = string.Empty;
    }

    private void LoadWeb(PhotoDatabase db)
    {
        ClearWeb();
        if (db.GetWebImage(_photoId) is { } info)
        {
            IsWebImage = true;
            if (_webSearchFor == _photoId)
            {
                IsWebSearching = _webSearching;
                WebSearchMessage = _webSearchMessage;
            }
            WebOriginalId = info.MatchKind == WebMatchKind.Rejected ? null : info.OriginalId;
            var links = new List<WebLinkItem> { new(L.T("Image"), info.ImageUrl) };
            links.AddRange(info.Pages.Select(p => new WebLinkItem(L.T("Page"), p)));
            WebLinks = links;
            var alt = string.IsNullOrWhiteSpace(info.AltText) ? string.Empty : "\n" + L.F("Texte alternatif sur le site : « {0} »", info.AltText);
            var candidates = db.GetWebCandidates(_photoId);
            WebCandidateCount = candidates.Count;
            var name = WebOriginalId is { } o ? db.GetFileNames([o]).GetValueOrDefault(o) ?? "?" : string.Empty;
            WebSummary = (info.MatchKind, WebOriginalId) switch
            {
                (WebMatchKind.Probable, not null) => L.F("Lien probable avec l'original : {0} ({1} %). À vérifier : comparez les deux images, puis confirmez ou refusez.",
                    name, Math.Round((info.MatchScore ?? 0) * 100)),
                (_, not null) => L.F("Original dans la bibliothèque : {0} ({1}).", name, Explain(info.MatchKind, info.MatchScore)),
                (WebMatchKind.Rejected, _) => L.T("Original proposé refusé : aucune recherche automatique pour cette image."),
                _ when candidates.Count > 0 => L.F("Original pas retrouvé avec certitude : {0} photo(s) ressemblante(s), la plus proche à {1} %.",
                    candidates.Count, Math.Round(candidates[0].Score * 100)),
                _ => L.T("Original pas retrouvé dans la bibliothèque (photo pas indexée, ou trop retouchée)."),
            } + alt;
            return;
        }
        var publications = db.GetWebPublications(_photoId);
        if (publications.Count == 0) return;
        IsPublished = true;
        WebCopies = publications.Select(p => p.WebPhotoId).Distinct().ToList();
        WebLinks = publications.SelectMany(p => new[] { new WebLinkItem(L.T("Page"), p.PageUrl), new WebLinkItem(L.T("Image"), p.ImageUrl) })
            .DistinctBy(l => l.Url).ToList();
        WebSummary = L.F("Publiée {0} fois sur {1} : {2}.", publications.Count,
            string.Join(", ", publications.Select(p => new Uri(p.SiteUrl).Host).Distinct()),
            string.Join(", ", publications.Select(p => Explain(p.MatchKind, p.MatchScore)).Distinct()));
    }

    internal static string Explain(WebMatchKind kind, double? score) => kind switch
    {
        WebMatchKind.Identical => L.T("même fichier"),
        WebMatchKind.Same => L.F("même image, autre taille ou compression, {0} %", Math.Round((score ?? 0) * 100).ToString(CultureInfo.InvariantCulture)),
        WebMatchKind.Probable => L.F("lien probable, {0} %", Math.Round((score ?? 0) * 100).ToString(CultureInfo.InvariantCulture)),
        WebMatchKind.AiConfirmed => L.F("confirmé par l'IA, confiance {0} %", Math.Round((score ?? 0) * 100).ToString(CultureInfo.InvariantCulture)),
        WebMatchKind.Manual => L.T("choisi par vous"),
        _ => string.Empty,
    };
}
