using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Backup;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Sauvegarde › Travail humain (2.6) : sauvegarde automatique du travail fait à la main (noms, corrections,
/// séries, mots-clés, tirages, collections…) dans un fichier JSON lisible, et réapplication après une reconstruction
/// de la base ou sur un autre ordinateur, avec un aperçu avant d'écrire quoi que ce soit.
/// </summary>
public sealed class HumanWorkWindow : Window
{
    private readonly MainViewModel _main;
    private readonly CheckBox _auto = new() { Content = L.T("Sauvegarder automatiquement le travail humain (à l'ouverture, toutes les heures et à la fermeture, seulement s'il a changé)") };
    private readonly TextBlock _folder = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly ListBox _backups = new() { MaxHeight = 180 };
    private readonly StackPanel _preview = new() { Spacing = 6 };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 };

    public HumanWorkWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Sauvegarde du travail humain");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 760;
        Height = 680;
        MinWidth = 520;
        MinHeight = 420;
        _auto.IsChecked = main.Settings.HumanWorkAutoBackup;
        _auto.IsCheckedChanged += (_, _) => _main.SetHumanWorkBackup(_auto.IsChecked == true, null);
        _backups.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<FileInfo>((f, _) => f is null ? new TextBlock() : new TextBlock
        {
            Text = L.F("{0} · {1} · {2} Ko", f.Name, f.LastWriteTime.ToString("g", CultureInfo.CurrentCulture), Math.Max(1, f.Length / 1024)),
            FontSize = 12,
        });
        _backups.DoubleTapped += async (_, _) =>
        {
            if (_backups.SelectedItem is FileInfo f) await PreviewAsync(f.FullName);
        };

        var choose = new Button { Content = L.T("Choisir le dossier…") };
        choose.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Dossier des sauvegardes du travail humain") });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } folder)
            {
                _main.SetHumanWorkBackup(_auto.IsChecked == true, folder);
                Refresh();
            }
        };
        var reset = new Button { Content = L.T("Dossier par défaut") };
        reset.Click += (_, _) =>
        {
            _main.SetHumanWorkBackup(_auto.IsChecked == true, string.Empty);
            Refresh();
        };
        var open = new Button { Content = L.T("Ouvrir le dossier") };
        open.Click += (_, _) =>
        {
            Directory.CreateDirectory(_main.HumanWorkFolder);
            if (Core.Platform.FileLauncher.OpenFolder(_main.HumanWorkFolder) is { } error) _info.Text = error;
        };
        var now = new Button { Content = L.T("Sauvegarder maintenant"), Classes = { "accent" } };
        now.Click += async (_, _) =>
        {
            _info.Text = await _main.BackupHumanWorkAsync() ?? string.Empty;
            Refresh();
        };
        var export = new Button { Content = L.T("Exporter vers un fichier…") };
        export.Click += async (_, _) => await ExportAsync();
        var applySelected = new Button { Content = L.T("Réappliquer la sauvegarde choisie…") };
        applySelected.Click += async (_, _) =>
        {
            if (_backups.SelectedItem is FileInfo f) await PreviewAsync(f.FullName);
            else _info.Text = L.T("Choisissez une sauvegarde dans la liste.");
        };
        var applyFile = new Button { Content = L.T("Réappliquer un fichier…") };
        applyFile.Click += async (_, _) =>
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.T("Sauvegarde du travail humain à réappliquer"),
                FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }, FilePickerFileTypes.All],
            });
            if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) await PreviewAsync(path);
        };

        var principle = new TextBlock
        {
            Text = L.T("PhotoDeepView peut reconstruire sa base à partir des originaux, mais ne dépend jamais de l'IA pour garder votre travail. Ce fichier contient seulement ce que vous avez fait vous-même : noms des personnes, descriptions et inventaires corrigés, réponses du chat gardées, séries, mots-clés ajoutés ou rangés, tirages et ventes, textes de publication, traductions corrigées, collections et exclusions. Chaque photo y est reconnue par l'empreinte de son contenu (SHA-256), pas par son chemin : il se réapplique après une reconstruction complète, sur un autre disque ou un autre ordinateur."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75,
        };
        var content = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                principle,
                _auto,
                new DockPanel { Children = { new TextBlock { Text = L.T("Dossier :"), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center }, _folder } },
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { choose, reset, open } },
                new TextBlock { Text = L.T("Sauvegardes (une par jour, les 30 derniers jours)"), FontWeight = FontWeight.SemiBold },
                _backups,
                new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { now, export, applySelected, applyFile } },
                _preview,
                _info,
            },
        };
        Content = new ScrollViewer { Content = new Border { Padding = new Thickness(16), Child = content } };
        Opened += (_, _) => Refresh();
    }

    private void Refresh()
    {
        _folder.Text = _main.HumanWorkFolder;
        _backups.ItemsSource = HumanWorkBackup.List(_main.HumanWorkFolder);
    }

    private async Task ExportAsync()
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L.T("Exporter le travail humain"),
            SuggestedFileName = Path.GetFileNameWithoutExtension(_main.DatabasePath) + "-travail-humain.json",
            DefaultExtension = "json",
        });
        if (file?.TryGetLocalPath() is not { } target) return;
        var path = _main.DatabasePath;
        try
        {
            var count = await Task.Run(() =>
            {
                using var db = new PhotoDatabase(path);
                var work = db.ExportHumanWork() with { AppVersion = MainViewModel.AppVersion };
                File.WriteAllText(target, work.ToJson());
                return work.Photos.Count;
            });
            _info.Text = L.F("Travail humain de {0} photo(s) exporté : {1}", count, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _info.Text = ex.Message;
        }
    }

    private async Task PreviewAsync(string path)
    {
        _preview.Children.Clear();
        HumanWorkFile file;
        try
        {
            file = await Task.Run(() => HumanWorkFile.Load(path));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _info.Text = ex.Message;
            return;
        }
        var report = await _main.PreviewHumanWorkAsync(file);
        _preview.Children.Add(new TextBlock { Text = L.F("Aperçu : {0}", Path.GetFileName(path)), FontWeight = FontWeight.SemiBold, FontSize = 15 });
        var lines = new List<string>
        {
            L.F("{0} photo(s) avec du travail humain dans le fichier (sauvegardé le {1}).", report.Photos,
                file.ExportedUtc?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) ?? "?"),
            L.F("Retrouvées : {0} (par empreinte : {1}, par chemin : {2}, par nom et taille : {3}).", report.Matched, report.BySha256, report.ByPath, report.ByName),
            L.F("Non retrouvées : {0}.", report.Unmatched.Count),
            L.F("Fiches déjà corrigées autrement dans la base (conflits) : {0}.", report.Conflicts),
            L.F("Aussi : {0} personne(s), {1} série(s), {2} collection(s), {3} mot(s)-clé(s) rangé(s), {4} exclusion(s).",
                report.Persons, report.Series, report.Collections, file.KeywordTree.Count, file.Exclusions.Count),
        };
        foreach (var line in lines) _preview.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap });
        if (report.Unmatched.Count > 0)
        {
            _preview.Children.Add(new TextBlock
            {
                Text = string.Join("\n", report.Unmatched.Take(20)) + (report.Unmatched.Count > 20 ? "\n" + L.F("… et {0} autre(s).", report.Unmatched.Count - 20) : string.Empty),
                FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap,
            });
        }
        var replace = new CheckBox
        {
            Content = L.T("En cas de conflit, remplacer la fiche de la base par celle du fichier"),
            IsVisible = report.Conflicts > 0,
        };
        var apply = new Button { Content = L.T("Réappliquer"), Classes = { "accent" }, IsEnabled = report.Matched > 0 || !file.IsEmpty };
        apply.Click += async (_, _) =>
        {
            apply.IsEnabled = false;
            try
            {
                var result = await _main.ApplyHumanWorkAsync(file, replace.IsChecked == true);
                _info.Text = _main.Status + (result.PendingFaces > 0
                    ? " " + L.F("{0} nom(s) de visage attendent la recherche des visages : ils seront posés automatiquement.", result.PendingFaces)
                    : string.Empty);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or Microsoft.Data.Sqlite.SqliteException)
            {
                _info.Text = ex.Message;
            }
            _preview.Children.Clear();
            Refresh();
        };
        _preview.Children.Add(replace);
        _preview.Children.Add(new TextBlock
        {
            Text = L.T("Rien n'est effacé : la base est complétée. Une sauvegarde de son travail humain actuel est faite juste avant."),
            FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap,
        });
        _preview.Children.Add(apply);
    }
}
