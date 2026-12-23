using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using PhotoDeepView.App.Resources;
using PhotoDeepView.Core.Faces;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Saisie du nom d'une personne (fenêtre Personnes › Nommer, Renommer) avec auto-complétion des noms déjà connus (2.3).
/// La liste se filtre à chaque lettre, les personnes les plus souvent nommées en tête ; ↓ puis Entrée choisit un nom,
/// Entrée valide. Renvoie null si l'utilisateur annule.
/// </summary>
public sealed class NamePromptWindow : Window
{
    private readonly AutoCompleteBox _input = new()
    {
        FilterMode = AutoCompleteFilterMode.Custom,
        MinimumPrefixLength = 1,
        MinimumPopulateDelay = TimeSpan.Zero,
        MaxDropDownHeight = 260,
        IsTextCompletionEnabled = false,
    };
    private readonly TextBlock _hint = new() { FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
    private readonly IReadOnlyList<Person> _persons;
    private readonly long? _renaming;

    /// <param name="persons">Personnes déjà nommées.</param>
    /// <param name="initial">Texte de départ (nom actuel pour Renommer).</param>
    /// <param name="renaming">Personne renommée : elle n'est pas proposée à elle-même.</param>
    public NamePromptWindow(IReadOnlyList<Person> persons, string initial, long? renaming = null)
    {
        _renaming = renaming;
        _persons = NameSuggester.Order(persons.Where(p => p.Id != renaming));
        Title = Strings.PeopleTitle;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _input.ItemsSource = _persons;
        _input.ItemFilter = (search, item) => item is Person p && NameSuggester.Matches(p.Name, search);
        _input.ItemSelector = (_, item) => item is Person p ? p.Name : string.Empty;
        _input.ValueMemberBinding = new Avalonia.Data.Binding(nameof(Person.Name));
        _input.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Person>((p, _) => new DockPanel
        {
            Children =
            {
                new TextBlock
                {
                    [DockPanel.DockProperty] = Dock.Right,
                    Text = L.F("{0} visage(s)", p?.FaceCount ?? 0), FontSize = 11, Opacity = 0.6, Margin = new Thickness(12, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                },
                new TextBlock { Text = p?.Name, VerticalAlignment = VerticalAlignment.Center },
            },
        });
        _input.Text = initial;
        _input.TextChanged += (_, _) => UpdateHint();

        var ok = new Button { Content = Strings.PeopleNameOk, Classes = { "accent" }, IsDefault = true };
        ok.Click += (_, _) => Close(string.IsNullOrWhiteSpace(_input.Text) ? null : _input.Text.Trim());
        var cancel = new Button { Content = Strings.Cancel, IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        // Entrée dans la liste ouverte choisit le nom (géré par la liste) ; liste fermée, Entrée valide.
        _input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !_input.IsDropDownOpen && !string.IsNullOrWhiteSpace(_input.Text))
            {
                e.Handled = true;
                Close(_input.Text.Trim());
            }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(20), Spacing = 10,
            Children =
            {
                new TextBlock { Text = Strings.PeopleNamePrompt, TextWrapping = TextWrapping.Wrap },
                _input,
                _hint,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8, Children = { cancel, ok } },
            },
        };
        Opened += (_, _) =>
        {
            _input.Focus();
            if (_input.GetVisualDescendants().OfType<TextBox>().FirstOrDefault() is { } box) box.SelectAll();
        };
        UpdateHint();
    }

    /// <summary>Dit si le nom tapé rejoint une personne existante (même nom aux accents et majuscules près) ou en crée une.</summary>
    private void UpdateHint()
    {
        var text = _input.Text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            _hint.Text = _persons.Count == 0 ? string.Empty : L.T("Tapez les premières lettres : les noms déjà connus sont proposés.");
            return;
        }
        var existing = NameSuggester.Existing(_persons, text);
        _hint.Text = existing is not null
            ? L.F("Ajouté à la personne existante « {0} » ({1} visage(s)).", existing.Name, existing.FaceCount)
            : _renaming is null ? L.F("Nouvelle personne : « {0} ».", text) : string.Empty;
    }
}
