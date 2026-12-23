using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.Resources;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Background;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Clic droit › Analyse par l'IA › Description, Contenu détaillé, ou les deux (2.13) : ce qui existe déjà et quel modèle
/// l'a fait, le modèle à utiliser, et les photos à traiter. Renvoie la demande, ou null si l'utilisateur annule.
/// </summary>
public sealed class AnalysisWindow : Window
{
    private readonly IReadOnlyList<AnalysisState> _states;
    private readonly IReadOnlyList<AnalysisPart> _parts;
    private readonly ComboBox _models = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly RadioButton _missing = new() { GroupName = "scope", Content = L.T("Seulement ce qui manque ou vient d'un autre modèle") };
    private readonly RadioButton _all = new() { GroupName = "scope", Content = L.T("Tout mettre à jour") };
    private readonly CheckBox _edited = new();
    private readonly TextBlock _todo = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
    private readonly Button _start = new() { Content = L.T("Lancer"), Classes = { "accent" }, IsDefault = true };
    private readonly CancellationTokenSource _closed = new();
    private bool _scopeChosen;
    private bool _updating;

    /// <param name="states">État des photos choisies.</param>
    /// <param name="parts">Ce qu'il faut faire.</param>
    /// <param name="fileName">Nom du fichier s'il n'y a qu'une photo.</param>
    /// <param name="models">Modèles au choix, avec les modèles annoncés par le serveur (vide au départ).</param>
    /// <param name="listModels">Demande au serveur principal ses autres modèles.</param>
    public AnalysisWindow(IReadOnlyList<AnalysisState> states, IReadOnlyList<AnalysisPart> parts, string? fileName,
        Func<IReadOnlyList<string>, IReadOnlyList<AnalysisModelChoice>> models, Func<CancellationToken, Task<IReadOnlyList<string>>> listModels)
    {
        _states = states;
        _parts = parts;
        Title = parts.Count > 1 ? L.T("Description et contenu détaillé par l'IA")
            : parts[0] == AnalysisPart.Description ? L.T("Description par l'IA") : L.T("Contenu détaillé par l'IA");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 580;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var content = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        content.Children.Add(new TextBlock
        {
            Text = states.Count == 1 && fileName is not null ? fileName : L.F("{0} photos sélectionnées", states.Count),
            FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap,
        });
        foreach (var part in parts)
        {
            content.Children.Add(new TextBlock { Text = Existing(part), TextWrapping = TextWrapping.Wrap });
        }

        content.Children.Add(new TextBlock { Text = L.T("Modèle à utiliser :"), Margin = new Thickness(0, 6, 0, 0) });
        content.Children.Add(_models);
        content.Children.Add(_missing);
        content.Children.Add(_all);
        var edited = states.Count(s => parts.Any(s.IsEdited));
        _edited.Content = new TextBlock
        {
            Text = L.F("Remplacer aussi ce qui a été corrigé à la main ({0} photo(s))", edited), TextWrapping = TextWrapping.Wrap,
        };
        _edited.IsVisible = edited > 0;
        content.Children.Add(_edited);
        content.Children.Add(_todo);
        content.Children.Add(new TextBlock
        {
            Text = L.T("La version remplacée est gardée : Analyse par l'IA › Revenir à la version précédente. « Pause » et « Arrêter » restent disponibles pendant l'analyse."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75,
        });
        var cancel = new Button { Content = Strings.Cancel, IsCancel = true };
        content.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, _start },
        });
        Content = content;

        cancel.Click += (_, _) => Close(null);
        _start.Click += (_, _) => Close(Request);
        _models.SelectionChanged += (_, _) =>
        {
            if (!_updating) Refresh();
        };
        _edited.IsCheckedChanged += (_, _) => Refresh();
        _missing.IsCheckedChanged += (_, _) => ScopeChanged();
        _all.IsCheckedChanged += (_, _) => ScopeChanged();
        Closed += (_, _) => _closed.Cancel();
        Opened += async (_, _) =>
        {
            var listed = await listModels(_closed.Token);
            if (!_closed.IsCancellationRequested && listed.Count > 0) ShowModels(models(listed));
        };
        ShowModels(models([]));
    }

    internal ComboBox Models => _models;
    internal RadioButton OnlyMissing => _missing;
    internal RadioButton Everything => _all;
    internal CheckBox IncludeEdited => _edited;
    internal Button Start => _start;
    internal string TodoText => _todo.Text ?? string.Empty;

    /// <summary>La demande telle qu'elle est choisie dans la fenêtre.</summary>
    internal AnalysisRequest? Request => _models.SelectedItem is AnalysisModelChoice choice
        ? new AnalysisRequest(Select(AnalysisPart.Description, choice), Select(AnalysisPart.Elements, choice), choice.Servers, _edited.IsChecked == true)
        : null;

    private IReadOnlyList<long> Select(AnalysisPart part, AnalysisModelChoice choice) => !_parts.Contains(part) ? []
        : AnalysisPlan.Select(_states, part, choice.Models, _missing.IsChecked == true, _edited.IsChecked == true);

    private string Existing(AnalysisPart part)
    {
        var name = part == AnalysisPart.Description ? L.T("Description") : L.T("Contenu détaillé");
        if (_states.Count != 1) return L.F("{0} : {1}.", name, AnalysisPlan.Describe(_states, part));
        var state = _states[0];
        return L.F("{0} : {1}.", name, !state.Has(part) ? L.T("pas encore")
            : (string.IsNullOrWhiteSpace(state.ModelOf(part)) ? L.T("déjà faite, modèle inconnu") : L.F("déjà faite avec {0}", state.ModelOf(part)!))
              + (state.IsEdited(part) ? L.T(", corrigée à la main") : string.Empty));
    }

    /// <summary>Remplit la liste sans perdre le modèle déjà choisi.</summary>
    private void ShowModels(IReadOnlyList<AnalysisModelChoice> choices)
    {
        var current = (_models.SelectedItem as AnalysisModelChoice)?.Label;
        _updating = true;
        _models.ItemsSource = choices;
        _models.SelectedItem = choices.FirstOrDefault(c => c.Label == current) ?? choices.FirstOrDefault();
        _updating = false;
        Refresh();
    }

    private void ScopeChanged()
    {
        if (_updating) return;
        _scopeChosen = true;
        Refresh();
    }

    private void Refresh()
    {
        if (_models.SelectedItem is not AnalysisModelChoice choice)
        {
            _start.IsEnabled = false;
            _todo.Text = L.T("Choisissez d'abord un modèle d'IA dans les Paramètres.");
            return;
        }
        if (!_scopeChosen)
        {
            // Au départ : seulement l'utile ; si ce modèle a déjà tout fait, tout refaire est la seule demande possible.
            _updating = true;
            var useful = _parts.Any(p => AnalysisPlan.Select(_states, p, choice.Models, onlyMissingOrOther: true, includeEdited: true).Count > 0);
            _missing.IsChecked = useful;
            _all.IsChecked = !useful;
            _updating = false;
        }
        var lines = new List<string>();
        var total = 0;
        foreach (var part in _parts)
        {
            var count = Select(part, choice).Count;
            total += count;
            lines.Add(part == AnalysisPart.Description ? L.F("{0} description(s)", count) : L.F("{0} contenu(s) détaillé(s)", count));
        }
        _start.IsEnabled = total > 0;
        _todo.Text = total > 0 ? L.F("À faire : {0}.", string.Join(", ", lines)) : L.T("Rien à faire avec ces choix.");
    }
}
