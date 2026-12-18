using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Search.Filters;

namespace PhotoDeepView.App.Views;

/// <summary>2.7 : aide du langage de filtres, dans la langue de l'interface (champs, opérateurs, exemples à essayer).</summary>
public sealed class FilterHelpWindow : Window
{
    public FilterHelpWindow(Action<string> tryExample)
    {
        Title = L.T("Langage de filtres");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 760;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        string W(string id) => FilterVocabulary.LogicWord(id);
        string V(string id) => FilterVocabulary.ValueWord(id);
        string F(string id) => FilterVocabulary.FieldWord(id);

        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        panel.Children.Add(Para(L.T("Écrivez « ? » au début du champ de recherche, puis des conditions « champ opérateur valeur ». Les conditions qui se suivent doivent toutes être remplies. La requête est vérifiée avant d'être exécutée : une erreur s'affiche sous le champ, avec l'endroit à corriger.")));

        panel.Children.Add(Title2(L.T("Exemples")));
        var examples = new[]
        {
            $"? {F("lens")}:85mm {W("and")} {F("iso")}>=3200",
            $"? {F("person")}:Marie {W("and")} {F("rating")}>=4 {W("not")} {F("keyword")}:{L.T("mariage")}",
            $"? {F("camera")}:\"Z 8\" {W("and")} ({F("focal")}<35 {W("or")} {F("orientation")}:{V("landscape")}) {W("sort")}:{F("date")}-",
            $"? {F("year")}=2026 {W("and")} {F("described")}:{V("no")}",
            $"? {F("state")}:{V("offline")} {W("and")} {F("type")}:{V("raw")}",
            $"? {F("date")}>=2026-05 {W("and")} {F("description")}~\"{L.T("coucher de soleil")}\"",
            $"? {F("year")}=2026 | {L.T("enfants qui jouent sur la plage")}",
        };
        foreach (var example in examples)
        {
            var button = new Button { Content = L.T("Essayer") };
            button.Click += (_, _) => tryExample(example);
            var row = new DockPanel { Children = { button, new SelectableTextBlock { Text = example, FontFamily = new FontFamily("Menlo, Consolas, monospace"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) } } };
            DockPanel.SetDock(button, Dock.Left);
            panel.Children.Add(row);
        }

        panel.Children.Add(Title2(L.T("Opérateurs")));
        panel.Children.Add(Para(L.F("« : » correspond (contient pour un texte, égal pour un nombre) · « = » égal · « != » différent · « < » « > » « <= » « >= » plus petit, plus grand · « ~ » contient. Combinaisons : « {0} » (ou « && », ou un simple espace), « {1} » (ou « || »), « {2} » (ou « ! »), parenthèses. Tri : « {3}:{4}- » (décroissant) ou « {3}:{4}+ » (croissant).",
            W("and"), W("or"), W("not"), W("sort"), F("date"))));
        panel.Children.Add(Para(L.F("Une valeur avec des espaces se met entre guillemets : « {0}:\"Marie Curie\" ». « * » veut dire « renseigné » : « {0}:* » (une personne nommée), « {1} {2}:* » (aucun mot-clé). Le texte après « | » est cherché comme d'habitude, classique ou en langage naturel, parmi les photos trouvées.",
            F("person"), W("not"), F("keyword"))));
        panel.Children.Add(Para(L.T("Majuscules et accents sont ignorés. Les mots anglais (lens, person, and, or…) sont toujours acceptés. Une requête enregistrée (bouton ★) est gardée indépendamment de la langue et s'affiche dans celle de l'interface.")));

        panel.Children.Add(Title2(L.T("Champs")));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*"), ColumnSpacing = 14, RowSpacing = 4 };
        var r = 0;
        foreach (var field in FilterField.All)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var words = FilterVocabulary.Current.Fields.GetValueOrDefault(field.Id) ?? [F(field.Id)];
            var name = new TextBlock { Text = words[0], FontWeight = FontWeight.SemiBold, FontFamily = new FontFamily("Menlo, Consolas, monospace") };
            var synonyms = new TextBlock { Text = string.Join(", ", words.Skip(1)), Opacity = 0.7, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            var detail = new TextBlock { Text = FilterSuggester.Describe(field), TextWrapping = TextWrapping.Wrap, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(name, r);
            Grid.SetRow(synonyms, r);
            Grid.SetColumn(synonyms, 1);
            Grid.SetRow(detail, r);
            Grid.SetColumn(detail, 2);
            grid.Children.Add(name);
            grid.Children.Add(synonyms);
            grid.Children.Add(detail);
            r++;
        }
        panel.Children.Add(grid);

        panel.Children.Add(Title2(L.T("Sécurité")));
        panel.Children.Add(Para(L.F("Une requête n'est jamais transformée telle quelle en commande pour la base : elle est analysée, chaque champ est vérifié dans une liste fermée et chaque valeur passe comme simple donnée. La recherche se fait en lecture seule ; elle est limitée à {0} caractères, {1} conditions, {2} niveaux de parenthèses et {3} secondes.",
            FilterQuery.MaxLength, FilterQuery.MaxConditions, FilterQuery.MaxDepth, (int)Core.Storage.PhotoDatabase.FilterTimeout.TotalSeconds)));

        Content = new ScrollViewer { Content = panel };
    }

    private static TextBlock Para(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static TextBlock Title2(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 15, Margin = new Thickness(0, 8, 0, 0) };
}
