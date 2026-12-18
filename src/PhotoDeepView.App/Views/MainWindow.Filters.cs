using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Search.Filters;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>2.7 : auto-complétion et aide du langage de filtres, requêtes enregistrées.</summary>
public partial class MainWindow
{
    private bool _suggestionChosenByKeyboard;
    private FilterHelpWindow? _filterHelp;

    private void InitFilterUi()
    {
        ToolTip.SetTip(FilterHelpButton, L.T("Aide du langage de filtres : écrivez « ? » puis des conditions, par exemple « ? objectif:85mm et iso>=3200 »."));
        ToolTip.SetTip(SavedQueriesButton, L.T("Mes requêtes : enregistrer la requête affichée, en rouvrir une, en faire une collection ou un critère de priorité."));
        SearchBox.AddHandler(KeyDownEvent, SearchBox_KeyDown, RoutingStrategies.Tunnel);
        SearchBox.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty || e.Property == TextBox.CaretIndexProperty)
            {
                Dispatcher.UIThread.Post(UpdateSuggestions);
            }
        };
        SearchBox.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!SuggestionList.IsKeyboardFocusWithin && !SuggestionList.IsPointerOver) SuggestionPopup.IsOpen = false;
        });
        SuggestionList.Tapped += (_, _) =>
        {
            if (SuggestionList.SelectedItem is FilterSuggestion s) AcceptSuggestion(s);
        };
    }

    private void UpdateSuggestions()
    {
        var text = SearchBox.Text ?? string.Empty;
        if (!SearchBox.IsFocused || !FilterQuery.IsFilter(text))
        {
            SuggestionPopup.IsOpen = false;
            return;
        }
        var list = Vm.GetFilterSuggestions(text, SearchBox.CaretIndex);
        // Rien à proposer, ou seulement ce qui est déjà écrit.
        if (list.Count == 0 || (list.Count == 1 && list[0].Apply(text) == text))
        {
            SuggestionPopup.IsOpen = false;
            return;
        }
        SuggestionList.ItemsSource = list;
        SuggestionList.SelectedIndex = 0;
        _suggestionChosenByKeyboard = false;
        SuggestionPopup.IsOpen = true;
    }

    private void AcceptSuggestion(FilterSuggestion suggestion)
    {
        var text = SearchBox.Text ?? string.Empty;
        if (suggestion.Start + suggestion.Length > text.Length) return;
        SearchBox.Text = suggestion.Apply(text);
        SearchBox.CaretIndex = suggestion.Start + suggestion.Text.Length;
        SuggestionPopup.IsOpen = false;
        SearchBox.Focus();
        Dispatcher.UIThread.Post(UpdateSuggestions);
    }

    private void SearchBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (!SuggestionPopup.IsOpen || SuggestionList.ItemCount == 0) return;
        switch (e.Key)
        {
            case Key.Down:
                SuggestionList.SelectedIndex = Math.Min(SuggestionList.ItemCount - 1, SuggestionList.SelectedIndex + 1);
                SuggestionList.ScrollIntoView(SuggestionList.SelectedIndex);
                _suggestionChosenByKeyboard = true;
                e.Handled = true;
                break;
            case Key.Up:
                SuggestionList.SelectedIndex = Math.Max(0, SuggestionList.SelectedIndex - 1);
                SuggestionList.ScrollIntoView(SuggestionList.SelectedIndex);
                _suggestionChosenByKeyboard = true;
                e.Handled = true;
                break;
            case Key.Tab:
            case Key.Enter when _suggestionChosenByKeyboard:
                if (SuggestionList.SelectedItem is FilterSuggestion s) AcceptSuggestion(s);
                e.Handled = true;
                break;
            case Key.Escape:
                SuggestionPopup.IsOpen = false;
                e.Handled = true;
                break;
            case Key.Enter:
                SuggestionPopup.IsOpen = false; // Entrée lance la recherche
                break;
        }
    }

    private void FilterHelp_Click(object? sender, RoutedEventArgs e) => ShowFilterHelp();

    private void ShowFilterHelp()
    {
        if (_filterHelp is { } open)
        {
            open.Activate();
            return;
        }
        _filterHelp = new FilterHelpWindow(example => RunSafely(async () =>
        {
            Vm.SearchText = example;
            await Vm.SearchCommand.ExecuteAsync(null);
        }));
        _filterHelp.Closed += (_, _) => _filterHelp = null;
        _filterHelp.Show(this);
    }

    private void SavedQueries_Click(object? sender, RoutedEventArgs e)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var save = new MenuItem { Header = L.T("Enregistrer la requête affichée…"), IsEnabled = Vm.IsFilterQuery };
        save.Click += async (_, _) => await SaveQueryAsync();
        menu.Items.Add(save);
        menu.Items.Add(new Separator());
        if (Vm.SavedQueries.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = L.T("Aucune requête enregistrée : écrivez une requête commençant par « ? », puis enregistrez-la ici."), IsEnabled = false });
        }
        foreach (var query in Vm.SavedQueries)
        {
            var item = new MenuItem { Header = query.Name };
            ToolTip.SetTip(item, query.IsValid ? query.Display : L.F("{0} (refusée : elle n'est pas exécutée)", query.Display));
            var run = new MenuItem { Header = L.T("Afficher les photos"), IsEnabled = query.IsValid };
            run.Click += (_, _) => RunSafely(() => Vm.RunSavedQueryAsync(query));
            var collection = new MenuItem { Header = L.T("En faire une collection intelligente"), IsEnabled = query.IsValid };
            collection.Click += (_, _) => Vm.SavedQueryToCollection(query);
            var priority = new MenuItem { Header = L.T("Ajouter aux priorités de la description par l'IA"), IsEnabled = query.IsValid };
            priority.Click += (_, _) => Vm.SavedQueryToPriority(query);
            var delete = new MenuItem { Header = L.T("Supprimer la requête") };
            delete.Click += (_, _) => Vm.DeleteSavedQuery(query);
            item.Items.Add(run);
            item.Items.Add(collection);
            item.Items.Add(priority);
            item.Items.Add(new Separator());
            item.Items.Add(delete);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var help = new MenuItem { Header = L.T("Aide du langage de filtres…") };
        help.Click += (_, _) => ShowFilterHelp();
        menu.Items.Add(help);
        menu.ShowAt(SavedQueriesButton);
    }

    private async Task SaveQueryAsync()
    {
        var name = await new TextPromptWindow(L.T("Enregistrer la requête"), L.T("Nom de la requête :"), string.Empty, L.T("Enregistrer"))
            .ShowDialog<string?>(this);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (Vm.SaveCurrentQuery(name) is { } error) Vm.Status = error;
    }
}
