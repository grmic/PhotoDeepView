using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Sauvegarde et transfert › Exporter une archive à partager (2.9) : quelles photos, ce qui est anonymisé,
/// la taille des aperçus et le mot de passe. Renvoie les options choisies, ou null si l'utilisateur annule.
/// </summary>
public sealed class ShareArchiveWindow : Window
{
    private readonly ComboBox _scope = new() { MinWidth = 320 };
    private readonly CheckBox _anonymize = new() { Content = L.T("Anonymiser"), IsChecked = true, FontWeight = FontWeight.SemiBold };
    private readonly CheckBox _persons = new() { Content = L.T("Noms des personnes remplacés par « Personne 1 », « Personne 2 »… (fiches, descriptions, mots-clés, séries, requêtes)"), IsChecked = true };
    private readonly CheckBox _faces = new() { Content = L.T("Empreintes et images des visages retirées (les cadres restent)"), IsChecked = true };
    private readonly CheckBox _location = new() { Content = L.T("Coordonnées GPS et lieux (ville, pays…) retirés"), IsChecked = true };
    private readonly CheckBox _identity = new() { Content = L.T("Numéros de série, propriétaire de l'appareil, auteur et copyright retirés"), IsChecked = true };
    private readonly CheckBox _clients = new() { Content = L.T("Acheteurs, lieux et notes des tirages et ventes retirés"), IsChecked = true };
    private readonly ComboBox _paths = new() { MinWidth = 320 };
    private readonly ComboBox _previews = new() { MinWidth = 160 };
    private readonly CheckBox _encrypt = new() { Content = L.T("Chiffrer avec un mot de passe (AES-256)"), IsChecked = true, FontWeight = FontWeight.SemiBold };
    private readonly TextBox _password = new() { PasswordChar = '•', PlaceholderText = L.T("Mot de passe"), Width = 260 };
    private readonly TextBox _confirm = new() { PasswordChar = '•', PlaceholderText = L.T("Confirmer le mot de passe"), Width = 260 };
    private readonly TextBlock _error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
    private readonly IReadOnlyList<(string Label, IReadOnlyCollection<long>? Ids)> _scopes;
    private static readonly int[] PreviewSizes = [0, 512, 1024, 1600];

    public ShareArchiveWindow(int total, IReadOnlyList<long> shown, IReadOnlyList<long> selected)
    {
        Title = L.T("Exporter une archive à partager");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 720;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var scopes = new List<(string, IReadOnlyCollection<long>?)> { (L.F("Toute la base ({0} photos)", total), null) };
        if (shown.Count > 0) scopes.Add((L.F("Photos affichées ({0})", shown.Count), shown));
        if (selected.Count > 0) scopes.Add((L.F("Photos sélectionnées ({0})", selected.Count), selected));
        _scopes = scopes;
        _scope.ItemsSource = scopes.Select(s => s.Item1).ToList();
        _scope.SelectedIndex = selected.Count > 1 ? scopes.Count - 1 : 0;

        _paths.ItemsSource = new[]
        {
            L.T("Chemins gardés tels quels"),
            L.T("Dossiers racine masqués (« Dossier 1 »…), sous-dossiers et noms de fichiers gardés"),
            L.T("Aucun nom de dossier ni de fichier d'origine (« photo-000123.jpg »)"),
        };
        _paths.SelectedIndex = 1;
        _previews.ItemsSource = new[] { L.T("Aucun aperçu"), "512 px", L.T("1024 px (conseillé)"), "1600 px" };
        _previews.SelectedIndex = 2;

        var details = new StackPanel { Spacing = 6, Margin = new Thickness(24, 0, 0, 0), Children = { _persons, _faces, _location, _identity, _clients, Row(L.T("Chemins :"), _paths) } };
        _anonymize.IsCheckedChanged += (_, _) => details.IsEnabled = _anonymize.IsChecked == true;
        var passwords = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(24, 0, 0, 0), Children = { _password, _confirm } };
        _encrypt.IsCheckedChanged += (_, _) => passwords.IsEnabled = _encrypt.IsChecked == true;

        var export = new Button { Content = L.T("Exporter…"), Classes = { "accent" }, IsDefault = true };
        export.Click += (_, _) => Validate();
        var cancel = new Button { Content = L.T("Annuler"), IsCancel = true };
        cancel.Click += (_, _) => Close(null);

        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 10,
                Children =
                {
                    new TextBlock
                    {
                        Text = L.T("Une archive à partager contient une copie de la base (descriptions, mots-clés, séries…) et, si vous le voulez, un aperçu de chaque photo, pour qu'on puisse la consulter sans les fichiers d'origine. La base ouverte n'est jamais modifiée : l'anonymisation se fait sur la copie, et les données retirées n'y restent pas."),
                        TextWrapping = TextWrapping.Wrap, Opacity = 0.8,
                    },
                    Row(L.T("Photos :"), _scope),
                    _anonymize,
                    details,
                    Row(L.T("Aperçus (sans métadonnées) :"), _previews),
                    _encrypt,
                    passwords,
                    new TextBlock
                    {
                        Text = L.F("Au moins {0} caractères. Sans le mot de passe, l'archive ne peut pas être ouverte : il n'existe aucun moyen de le retrouver. Transmettez-le par un autre moyen que l'archive.", ArchiveCrypto.MinPasswordLength),
                        TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7, Margin = new Thickness(24, 0, 0, 0),
                    },
                    new TextBlock
                    {
                        Text = L.T("Les descriptions peuvent encore citer des lieux ou des détails personnels écrits en toutes lettres : relisez-les si besoin."),
                        TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
                    },
                    _error,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, export } },
                },
            },
        };
    }

    private static StackPanel Row(string label, Control control) => new()
    {
        Orientation = Orientation.Horizontal, Spacing = 8,
        Children = { new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, control },
    };

    private void Validate()
    {
        string? password = null;
        if (_encrypt.IsChecked == true)
        {
            password = _password.Text ?? string.Empty;
            if (ArchiveCrypto.CheckPassword(password) is { } weak)
            {
                _error.Text = weak;
                return;
            }
            if (password != _confirm.Text)
            {
                _error.Text = L.T("Les deux mots de passe ne sont pas identiques.");
                return;
            }
        }
        var anonymize = _anonymize.IsChecked == true
            ? new AnonymizeOptions
            {
                Persons = _persons.IsChecked == true, FaceData = _faces.IsChecked == true, Location = _location.IsChecked == true,
                CameraIdentity = _identity.IsChecked == true, Clients = _clients.IsChecked == true, Paths = (SharePathMode)Math.Max(0, _paths.SelectedIndex),
            }
            : AnonymizeOptions.None;
        Close(new ShareOptions
        {
            PhotoIds = _scopes[Math.Max(0, _scope.SelectedIndex)].Ids,
            Anonymize = anonymize,
            PreviewSize = PreviewSizes[Math.Max(0, _previews.SelectedIndex)],
            Password = password,
        });
    }
}
