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
    }

    private void LoadWeb(PhotoDatabase db)
    {
        ClearWeb();
        if (db.GetWebImage(_photoId) is { } info)
        {
            IsWebImage = true;
            WebOriginalId = info.MatchKind == WebMatchKind.Rejected ? null : info.OriginalId;
            var links = new List<WebLinkItem> { new(L.T("Image"), info.ImageUrl) };
            links.AddRange(info.Pages.Select(p => new WebLinkItem(L.T("Page"), p)));
            WebLinks = links;
            var alt = string.IsNullOrWhiteSpace(info.AltText) ? string.Empty : "\n" + L.F("Texte alternatif sur le site : « {0} »", info.AltText);
            WebSummary = WebOriginalId is { } original
                ? L.F("Original dans la bibliothèque : {0} ({1}).", db.GetFileNames([original]).GetValueOrDefault(original) ?? "?", Explain(info.MatchKind, info.MatchScore)) + alt
                : (info.MatchKind == WebMatchKind.Rejected
                    ? L.T("Original proposé refusé : aucune recherche automatique pour cette image.")
                    : L.T("Original pas retrouvé dans la bibliothèque (photo pas indexée, ou trop retouchée).")) + alt;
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
        WebMatchKind.Probable => L.F("image très ressemblante, à vérifier, {0} %", Math.Round((score ?? 0) * 100).ToString(CultureInfo.InvariantCulture)),
        WebMatchKind.Manual => L.T("choisi par vous"),
        _ => string.Empty,
    };
}
