using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Publishing;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Textes de publication des photos choisies : légende, légende pour les réseaux et texte alternatif. Le modèle propose,
/// l'utilisateur corrige ; rien n'est enregistré sans « Enregistrer ».
/// </summary>
public sealed class PublishTextsWindow : Window
{
    private sealed class Draft
    {
        public required PublishDraft Texts { get; set; }
        public string? Model { get; init; }
        public bool Saved { get; set; }
    }

    private readonly MainViewModel _main;
    private readonly IReadOnlyList<PhotoItemViewModel> _photos;
    private readonly Dictionary<(long Id, string Language), Draft> _drafts = [];
    private int _index;
    private bool _loading;
    private CancellationTokenSource? _cts;

    private readonly Image _thumbnail = new() { Width = 200, Height = 200, Stretch = Stretch.Uniform };
    private readonly TextBlock _name = new() { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _position = new() { Opacity = 0.7, FontSize = 12 };
    private readonly ComboBox _language = new() { Width = 200 };
    private readonly TextBox _instructions = new()
    {
        AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 50,
        PlaceholderText = L.T("Consignes pour le modèle (facultatif) : ton, exposition à citer, mots-dièse à inclure…"),
    };
    private readonly TextBox _caption = Box(2);
    private readonly TextBox _social = Box(5);
    private readonly TextBox _alt = Box(2);
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.8 };
    private readonly Button _previous = new() { Content = "◀" };
    private readonly Button _next = new() { Content = "▶" };
    private readonly Button _write = new() { Content = L.T("Rédiger avec l'IA"), Classes = { "accent" } };
    private readonly Button _writeAll = new();
    private readonly Button _save = new() { Content = L.T("Enregistrer") };
    private readonly Button _saveAll = new();
    private readonly Button _stop = new() { Content = L.T("Arrêter"), IsVisible = false };

    public PublishTextsWindow(MainViewModel main, IReadOnlyList<PhotoItemViewModel> photos)
    {
        _main = main;
        _photos = photos;
        Title = L.T("Textes de publication");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 860;
        Height = 760;
        MinWidth = 620;
        MinHeight = 560;

        _language.ItemsSource = SettingsViewModel.TextLanguages;
        _language.SelectedItem = SettingsViewModel.TextLanguages.FirstOrDefault(l => l.Code == main.PublishLanguage) ?? SettingsViewModel.TextLanguages[0];
        _language.SelectionChanged += (_, _) => ShowCurrent();
        _instructions.Text = main.Settings.PublishInstructions;
        _writeAll.Content = L.F("Rédiger pour les {0} photos", photos.Count);
        _saveAll.Content = L.F("Enregistrer les {0} photos", photos.Count);
        _writeAll.IsVisible = _saveAll.IsVisible = photos.Count > 1;
        _previous.IsVisible = _next.IsVisible = photos.Count > 1;

        _previous.Click += (_, _) => Move(-1);
        _next.Click += (_, _) => Move(1);
        _write.Click += async (_, _) => await WriteAsync([_photos[_index]]);
        _writeAll.Click += async (_, _) => await WriteAsync(_photos);
        _save.Click += (_, _) => Save([_photos[_index]]);
        _saveAll.Click += (_, _) => Save(_photos);
        _stop.Click += (_, _) => _cts?.Cancel();
        foreach (var box in new[] { _caption, _social, _alt })
        {
            box.TextChanged += (_, _) => KeepEdits();
        }

        var header = new DockPanel
        {
            Children =
            {
                new Border { [DockPanel.DockProperty] = Dock.Left, Child = _thumbnail, Margin = new Thickness(0, 0, 16, 0) },
                new StackPanel
                {
                    Spacing = 8,
                    Children =
                    {
                        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _previous, _position, _next } },
                        _name,
                        new StackPanel
                        {
                            Orientation = Orientation.Horizontal, Spacing = 8,
                            Children = { new TextBlock { Text = L.T("Langue des textes :"), VerticalAlignment = VerticalAlignment.Center }, _language },
                        },
                        _instructions,
                    },
                },
            },
        };
        var fields = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                Field(L.T("Légende"), L.T("Une ou deux phrases pour un site, un livre ou un cartel d'exposition."), _caption, null),
                Field(L.T("Légende pour les réseaux"), L.T("Pour Instagram ou un autre réseau, avec mots-dièse."), _social, PublishingTextWriter.SocialMaxLength),
                Field(L.T("Texte alternatif"), L.T("Ce que montre l'image, pour les personnes malvoyantes (attribut alt d'une page web). Repris par le mini-site HTML."), _alt, PublishingTextWriter.AltTextMaxLength),
            },
        };
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { _write, _writeAll, _stop, _save, _saveAll } };
        var help = new TextBlock
        {
            Text = L.T("Le modèle voit la photo, sa description, ses mots-clés, les personnes reconnues, la date et le lieu. Relisez et corrigez avant d'enregistrer : rien n'est enregistré sans vous, et rien n'est écrit dans les fichiers. Les textes enregistrés peuvent être exportés (CSV, mini-site, planche-contact)."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        Content = new ScrollViewer
        {
            Content = new StackPanel { Margin = new Thickness(16), Spacing = 14, Children = { header, fields, buttons, _info, help } },
        };
        Opened += (_, _) => ShowCurrent();
        Closed += (_, _) => _cts?.Cancel();
    }

    private string Language => (_language.SelectedItem as LanguageOption)?.Code ?? "fr";

    private static TextBox Box(int lines) => new() { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 24 * lines };

    private static Control Field(string title, string help, TextBox box, int? max)
    {
        var count = new TextBlock { FontSize = 11, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Right };
        void Update()
        {
            var n = box.Text?.Length ?? 0;
            count.Text = max is { } m ? $"{n} / {m}" : $"{n}";
            count.Foreground = max is { } limit && n > limit ? Brushes.OrangeRed : null;
        }
        box.TextChanged += (_, _) => Update();
        Update();
        var copy = new Button { Content = L.T("Copier"), FontSize = 12, Padding = new Thickness(8, 2) };
        copy.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(box)?.Clipboard is { } clipboard && !string.IsNullOrEmpty(box.Text))
            {
                await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(clipboard, box.Text);
            }
        };
        return new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new DockPanel
                {
                    Children =
                    {
                        new StackPanel { [DockPanel.DockProperty] = Dock.Right, Orientation = Orientation.Horizontal, Spacing = 8, Children = { count, copy } },
                        new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                    },
                },
                new TextBlock { Text = help, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap },
                box,
            },
        };
    }

    private void Move(int delta)
    {
        _index = (_index + delta + _photos.Count) % _photos.Count;
        ShowCurrent();
    }

    /// <summary>Affiche le brouillon de la photo dans la langue choisie, sinon ses textes enregistrés.</summary>
    private void ShowCurrent()
    {
        var item = _photos[_index];
        _loading = true;
        _thumbnail.Source = item.Thumbnail;
        if (item.Thumbnail is null)
        {
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PhotoItemViewModel.Thumbnail) && _photos[_index] == item) _thumbnail.Source = item.Thumbnail;
            };
        }
        _name.Text = item.FileName;
        _position.Text = L.F("Photo {0} / {1}", _index + 1, _photos.Count);
        PublishDraft texts;
        if (_drafts.TryGetValue((item.Photo.Id, Language), out var draft))
        {
            texts = draft.Texts;
            _info.Text = draft.Saved ? L.T("Textes enregistrés.") : L.T("Textes proposés, pas encore enregistrés : relisez-les, puis Enregistrer.");
        }
        else
        {
            var saved = _main.GetPublishTexts(item.Photo.Id).Where(t => t.Language == Language).ToDictionary(t => t.Kind, t => t.Text);
            texts = new PublishDraft(saved.GetValueOrDefault(PublishKinds.Caption, string.Empty),
                saved.GetValueOrDefault(PublishKinds.Social, string.Empty), saved.GetValueOrDefault(PublishKinds.AltText, string.Empty));
            _info.Text = saved.Count > 0 ? L.T("Textes enregistrés.") : L.T("Aucun texte pour cette photo dans cette langue : Rédiger avec l'IA, ou écrivez-les vous-même.");
        }
        _caption.Text = texts.Caption;
        _social.Text = texts.Social;
        _alt.Text = texts.AltText;
        _loading = false;
    }

    private PublishDraft CurrentTexts() => new(_caption.Text ?? string.Empty, _social.Text ?? string.Empty, _alt.Text ?? string.Empty);

    /// <summary>Les corrections faites à la main restent dans le brouillon de la photo.</summary>
    private void KeepEdits()
    {
        if (_loading) return;
        var key = (_photos[_index].Photo.Id, Language);
        if (_drafts.TryGetValue(key, out var draft))
        {
            draft.Texts = CurrentTexts();
            draft.Saved = false;
        }
        else
        {
            _drafts[key] = new Draft { Texts = CurrentTexts() };
        }
    }

    private async Task WriteAsync(IReadOnlyList<PhotoItemViewModel> photos)
    {
        var language = Language;
        var instructions = _instructions.Text?.Trim() ?? string.Empty;
        _main.SavePublishPreferences(language, instructions);
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        SetBusy(true);
        int done = 0, failed = 0;
        try
        {
            foreach (var item in photos)
            {
                if (_drafts.TryGetValue((item.Photo.Id, language), out var existing) && !existing.Saved && photos.Count > 1)
                {
                    continue; // une photo déjà rédigée (ou corrigée) n'est pas réécrite par « Rédiger pour toutes »
                }
                _info.Text = photos.Count > 1
                    ? L.F("Le modèle rédige les textes de {0} ({1} / {2})…", item.FileName, done + failed + 1, photos.Count)
                    : L.F("Le modèle {0} rédige les textes…", _main.Settings.Vision.Model);
                try
                {
                    var texts = await _main.WritePublishTextsAsync(item.Photo.Id, language, instructions, cts.Token);
                    _drafts[(item.Photo.Id, language)] = new Draft { Texts = texts, Model = _main.Settings.Vision.Model };
                    done++;
                    if (_photos[_index] == item) ShowCurrent();
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or HttpRequestException
                    || ex is TaskCanceledException && !cts.IsCancellationRequested)
                {
                    failed++;
                    if (photos.Count == 1) _info.Text = L.F("Erreur : {0}", ex.Message);
                }
            }
            if (photos.Count > 1)
            {
                _info.Text = L.F("Textes proposés pour {0} photo(s), à relire avant d'enregistrer.", done)
                    + (failed > 0 ? " " + L.F("{0} échec(s) (fichier hors ligne ou réponse du modèle illisible).", failed) : string.Empty);
            }
            else if (done == 1)
            {
                _info.Text = L.T("Textes proposés, pas encore enregistrés : relisez-les, puis Enregistrer.");
            }
        }
        catch (OperationCanceledException)
        {
            _info.Text = L.T("Rédaction arrêtée.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _write.IsEnabled = _writeAll.IsEnabled = _save.IsEnabled = _saveAll.IsEnabled = !busy;
        _stop.IsVisible = busy;
    }

    private void Save(IReadOnlyList<PhotoItemViewModel> photos)
    {
        KeepEdits();
        var language = Language;
        var count = 0;
        foreach (var item in photos)
        {
            if (!_drafts.TryGetValue((item.Photo.Id, language), out var draft) || draft.Saved) continue;
            var texts = draft.Texts;
            if (texts.AltText.Length > PublishingTextWriter.AltTextMaxLength) texts = texts with { AltText = PublishingTextWriter.CleanAlt(texts.AltText) };
            _main.SavePublishTexts(item.Photo.Id, language, texts, draft.Model);
            draft.Texts = texts;
            draft.Saved = true;
            count++;
        }
        ShowCurrent();
        _info.Text = count == 0 ? L.T("Rien de nouveau à enregistrer.") : L.F("Textes enregistrés pour {0} photo(s).", count);
    }
}
