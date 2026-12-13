using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>« Ajouter à une série… » : choisir une série existante ou en nommer une nouvelle. Renvoie le nom, ou null.</summary>
public sealed class AddToSeriesWindow : Window
{
    public AddToSeriesWindow(IReadOnlyList<PhotoSeries> existing, int count)
    {
        Title = L.T("Ajouter à une série");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var newSeries = L.T("Nouvelle série…");
        var choices = existing.Select(s => s.Name).Prepend(newSeries).ToList();
        var combo = new ComboBox { ItemsSource = choices, SelectedIndex = existing.Count > 0 ? 1 : 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var name = new TextBox { PlaceholderText = L.T("Nom de la nouvelle série") };
        void Update() => name.IsVisible = combo.SelectedIndex == 0;
        combo.SelectionChanged += (_, _) => Update();
        Update();
        var ok = new Button { Content = L.T("Ajouter"), IsDefault = true, Classes = { "accent" } };
        ok.Click += (_, _) =>
        {
            var chosen = combo.SelectedIndex <= 0 ? name.Text?.Trim() : combo.SelectedItem as string;
            if (!string.IsNullOrWhiteSpace(chosen)) Close(chosen);
        };
        var cancel = new Button { Content = L.T("Annuler"), IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = L.F("Ajouter {0} photo(s) à :", count) },
                combo,
                name,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } },
            },
        };
        Opened += (_, _) => (name.IsVisible ? name : (Control)combo).Focus();
    }
}
