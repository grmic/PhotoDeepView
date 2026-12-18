using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.Controls;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Search;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Recherche avancée (2.6) : critères techniques ajoutés à la recherche classique ou en langage naturel.
/// Renvoie les critères choisis (vides pour « Effacer les critères »), ou null si on annule.
/// </summary>
public sealed class AdvancedSearchWindow : Window
{
    public AdvancedSearchWindow() : this(TechnicalFilter.None, [], [])
    {
    }

    public AdvancedSearchWindow(TechnicalFilter current, IReadOnlyList<string> cameras, IReadOnlyList<string> lenses)
    {
        Title = L.T("Recherche avancée");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 780;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var editor = new TechnicalFilterEditor();
        editor.SetChoices(cameras, lenses);
        editor.Load(current);
        var apply = new Button { Content = L.T("Appliquer"), Classes = { "accent" }, IsDefault = true };
        apply.Click += (_, _) => Close(editor.Read());
        var clear = new Button { Content = L.T("Effacer les critères") };
        clear.Click += (_, _) => Close(TechnicalFilter.None);
        var cancel = new Button { Content = L.T("Annuler"), IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 12,
            Children =
            {
                new TextBlock
                {
                    Text = L.T("Ces critères s'ajoutent à la recherche classique comme à la recherche en langage naturel. Vous pouvez aussi les écrire dans le champ de recherche : « 85 mm », « 24-70mm », « f/1.8 », « ISO 3200+ », « 1/1000 s », « format portrait », « 3:2 »."),
                    TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
                },
                editor,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { clear, cancel, apply } },
            },
        };
    }
}
