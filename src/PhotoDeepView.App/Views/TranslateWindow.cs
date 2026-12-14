using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Traduire les descriptions… : traduit les descriptions dans une autre langue, en tâche de fond.
/// Les descriptions d'origine ne changent pas ; les traductions corrigées à la main sont gardées sauf demande.
/// </summary>
public sealed class TranslateWindow : Window
{
    private readonly MainViewModel _main;
    private readonly ComboBox _language = new() { Width = 200 };
    private readonly RadioButton _all = new() { Content = L.T("Toute la base"), GroupName = "scope", IsChecked = true };
    private readonly RadioButton _shown = new() { Content = L.T("Les photos affichées dans la liste"), GroupName = "scope" };
    private readonly CheckBox _includeEdited = new() { Content = L.T("Retraduire aussi les traductions corrigées à la main") };
    private readonly TextBlock _count = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _start = new() { Classes = { "accent" } };

    public TranslateWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Traduire les descriptions");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 560;
        Height = 420;
        CanResize = false;
        var languages = SettingsViewModel.TextLanguages.Where(l => l.Code != main.Settings.Vision.Language).ToList();
        _language.ItemsSource = languages;
        _language.SelectedItem = languages.FirstOrDefault(l => l.Code == (main.Settings.Vision.Language == "en" ? "fr" : "en")) ?? languages.FirstOrDefault();
        foreach (var control in new Control[] { _language, _all, _shown, _includeEdited })
        {
            control.PropertyChanged += (_, e) =>
            {
                if (e.Property == Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty || e.Property == Avalonia.Controls.Primitives.ToggleButton.IsCheckedProperty) Count();
            };
        }
        _start.Click += (_, _) =>
        {
            var ids = Ids();
            if (ids.Count == 0 || _language.SelectedItem is not LanguageOption language) return;
            _ = _main.TranslateDescriptionsAsync(ids, language.Code);
            Close();
        };
        var cancel = new Button { Content = L.T("Annuler") };
        cancel.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children = { new TextBlock { Text = L.T("Traduire en :"), VerticalAlignment = VerticalAlignment.Center }, _language },
                },
                _all, _shown, _includeEdited, _count,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _start, cancel } },
                new TextBlock
                {
                    Text = L.T("Le modèle traduit le texte des descriptions (sans regarder les images), ligne « Mots-clés » comprise. Les descriptions d'origine ne changent pas ; les traductions s'affichent dans la fiche (Traduction) et la recherche les trouve aussi. Les photos dont la traduction est à jour sont passées. La tâche tourne en fond : Pause et Arrêter dans la fenêtre principale."),
                    TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
                },
            },
        };
        Opened += (_, _) => Count();
    }

    private IReadOnlyList<long> Ids()
    {
        if (_language.SelectedItem is not LanguageOption language) return [];
        var among = _shown.IsChecked == true ? _main.Results.Select(r => r.Photo.Id).ToList() : null;
        return _main.PhotosToTranslate(language.Code, among, _includeEdited.IsChecked == true);
    }

    private void Count()
    {
        var n = Ids().Count;
        _count.Text = _main.IsRunning
            ? L.T("Une tâche est déjà en cours : attendez qu'elle se termine.")
            : n == 0 ? L.T("Rien à traduire : toutes les descriptions concernées ont déjà une traduction à jour.") : L.F("{0} description(s) à traduire.", n);
        _start.Content = L.F("Traduire {0} description(s)", n);
        _start.IsEnabled = n > 0 && !_main.IsRunning;
    }
}
