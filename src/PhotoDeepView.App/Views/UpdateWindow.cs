using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.Resources;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Updates;

namespace PhotoDeepView.App.Views;

/// <summary>
/// « Rechercher une mise à jour » : une seule requête à la liste publique des versions sur GitHub, lancée par l'utilisateur.
/// PhotoDeepView ne télécharge ni n'installe rien : il propose seulement d'ouvrir la page de la nouvelle version.
/// </summary>
public sealed class UpdateWindow : Window
{
    private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap, FontSize = 15 };
    private readonly Button _open = new() { Content = Strings.UpdateOpenPage, IsVisible = false };
    private readonly CancellationTokenSource _cancel = new();
    private string _url = UpdateChecker.ReleasesPage;

    public UpdateWindow()
    {
        Title = Strings.UpdateTitle;
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _result.Text = L.T("Recherche d'une mise à jour…");
        _open.Click += async (_, _) =>
        {
            await Launcher.LaunchUriAsync(new Uri(_url));
            Close();
        };
        var close = new Button { Content = Strings.Close, IsCancel = true };
        close.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 14,
            Children =
            {
                _result,
                new TextBlock { Text = Strings.UpdatePrivacy, TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7 },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { _open, close } },
            },
        };
        Opened += async (_, _) => await CheckAsync();
        Closed += (_, _) => _cancel.Cancel();
    }

    private async Task CheckAsync()
    {
        var current = AppVersion.TryParse(AboutWindow.AppVersion) ?? new AppVersion(0, 0, 0, null);
        try
        {
            using var http = PhotoDeepView.Core.Platform.HttpClients.Create(TimeSpan.FromSeconds(15));
            var info = await UpdateChecker.CheckAsync(http, current, _cancel.Token);
            _url = info.Url ?? UpdateChecker.ReleasesPage;
            if (info.IsNewer)
            {
                var date = info.PublishedAt is { } d ? " " + L.F("Publiée le {0}.", d.ToLocalTime().ToString("d", System.Globalization.CultureInfo.CurrentCulture)) : string.Empty;
                _result.Text = L.F("La version {0} est disponible (vous avez la {1}).", info.Latest!, current) + date;
                _open.IsVisible = true;
                _open.IsDefault = true;
            }
            else
            {
                _result.Text = L.F("Vous avez la dernière version ({0}).", current);
            }
        }
        catch (OperationCanceledException) when (_cancel.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            _result.Text = L.F("Impossible de joindre GitHub : {0}", ex.Message);
            _open.Content = Strings.UpdateOpenReleases;
            _open.IsVisible = true;
        }
    }
}
