using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Files;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.App.Views;

/// <summary>
/// Fichier › Vérifier les fichiers… : photos en ligne, hors ligne (disque débranché) ou introuvables, recherche des
/// fichiers déplacés et aperçus pour la consultation hors ligne. Ne fait que lire le disque : seuls les chemins
/// enregistrés dans la base peuvent changer, après confirmation.
/// </summary>
public sealed class FilesCheckWindow : Window
{
    private readonly MainViewModel _main;
    private readonly StackPanel _summary = new() { Spacing = 8 };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 };
    private readonly StackPanel _movedPanel = new() { Spacing = 4 };
    private readonly CheckBox _offlinePreviews = new() { Content = L.T("Après chaque indexation, garder un aperçu des photos des disques externes pour les consulter débranchés") };
    private FileCheckReport? _report;
    private IReadOnlyList<MovedFile> _moved = [];
    private CancellationTokenSource? _searchCts;

    public FilesCheckWindow(MainViewModel main)
    {
        _main = main;
        Title = L.T("Vérifier les fichiers");
        Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://PhotoDeepView/Assets/app-icon.ico")));
        Width = 720;
        Height = 620;
        MinWidth = 520;
        MinHeight = 420;
        _offlinePreviews.IsChecked = main.Settings.OfflinePreviews;
        _offlinePreviews.IsCheckedChanged += (_, _) => _main.SetOfflinePreviews(_offlinePreviews.IsChecked == true);

        var recheck = new Button { Content = L.T("Vérifier à nouveau") };
        recheck.Click += async (_, _) => await CheckAsync();
        var help = new TextBlock
        {
            Text = L.T("Une photo hors ligne est sur un disque externe ou un partage réseau qui n'est pas branché : sa fiche, sa vignette et son aperçu restent consultables. Une photo introuvable n'est plus à son chemin alors que son disque est là : elle a été déplacée, renommée ou supprimée. PhotoDeepView ne déplace, ne renomme et ne supprime aucun fichier ; il ne change que les chemins enregistrés dans sa base, et seulement si vous le confirmez."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        };
        var content = new StackPanel
        {
            Spacing = 12,
            Children = { _summary, _movedPanel, _info, _offlinePreviews, recheck, help },
        };
        Content = new ScrollViewer { Content = new Border { Padding = new Thickness(16), Child = content } };
        Opened += async (_, _) => await CheckAsync();
        Closed += (_, _) => _searchCts?.Cancel();
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 15 };

    private Button Action(string text, Func<Task> action, bool accent = false)
    {
        var b = new Button { Content = text };
        if (accent) b.Classes.Add("accent");
        b.Click += async (_, _) =>
        {
            try
            {
                await action();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
            {
                _info.Text = ex.Message;
            }
        };
        return b;
    }

    public async Task CheckAsync()
    {
        _summary.Children.Clear();
        _summary.Children.Add(new TextBlock { Text = L.T("Vérification des fichiers…") });
        (_report, _moved) = await _main.CheckFilesAsync();
        _movedPanel.Children.Clear();
        Fill();
        if (_moved.Count > 0) ShowMoved();
    }

    private void Fill()
    {
        if (_report is not { } report) return;
        _summary.Children.Clear();
        var online = report.With(FileState.Online);
        var offline = report.With(FileState.Offline);
        var movedIds = _moved.Select(m => m.PhotoId).ToHashSet();
        var missing = report.With(FileState.Missing).Where(id => !movedIds.Contains(id)).ToList();
        // 2.6 : quatre états. Une photo inaccessible n'est pas forcément supprimée.
        _summary.Children.Add(Heading(L.F("{0} photo(s) vérifiée(s)", report.States.Count)));
        _summary.Children.Add(Row(L.F("{0} : {1}", FileStates.Label(FileState.Online), online.Count),
            Action(L.T("Afficher dans la liste"), () => Show(online, FileStates.Label(FileState.Online)))));
        _summary.Children.Add(Row(L.F("{0} : {1}", FileStates.Label(FileState.Offline), offline.Count),
            Action(L.T("Afficher dans la liste"), () => Show(offline, FileStates.Label(FileState.Offline)))));
        _summary.Children.Add(Row(L.F("{0} : {1}", FileStates.Label(FileState.Moved), movedIds.Count),
            Action(L.T("Afficher dans la liste"), () => Show([.. movedIds], FileStates.Label(FileState.Moved)))));
        _summary.Children.Add(Row(L.F("{0} : {1}", FileStates.Label(FileState.Missing), missing.Count),
            Action(L.T("Afficher dans la liste"), () => Show(missing, FileStates.Label(FileState.Missing)))));

        // Hors ligne, par disque.
        if (report.OfflineByVolume.Count > 0)
        {
            _summary.Children.Add(Heading(L.F("Disque hors ligne : {0}", offline.Count)));
            foreach (var (root, ids) in report.OfflineByVolume.OrderBy(v => v.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                _summary.Children.Add(Row(L.F("Disque « {0} » : {1} photo(s)", VolumeInfo.DisplayName(root), ids.Count),
                    Action(L.T("Afficher dans la liste"), () => Show(ids, L.F("hors ligne : {0}", VolumeInfo.DisplayName(root))))));
            }
        }

        // Disques externes branchés : préparer leurs aperçus pour plus tard.
        var external = report.States.Where(s => s.Value == FileState.Online).Select(s => s.Key).ToHashSet();
        var onlineVolumes = OnlineExternalVolumes(external);
        if (onlineVolumes.Count > 0)
        {
            _summary.Children.Add(Heading(L.T("Disques externes branchés")));
            foreach (var (root, ids) in onlineVolumes)
            {
                _summary.Children.Add(Row(L.F("Disque « {0} » : {1} photo(s)", VolumeInfo.DisplayName(root), ids.Count),
                    Action(L.T("Préparer la consultation hors ligne"), async () =>
                    {
                        if (_main.IsRunning)
                        {
                            _info.Text = L.T("Une tâche est déjà en cours : attendez qu'elle se termine.");
                            return;
                        }
                        _info.Text = L.T("Préparation des aperçus : suivez l'avancement dans la fenêtre principale.");
                        await _main.ComputeOfflinePreviewsAsync(ids);
                        _info.Text = _main.Status;
                    })));
            }
        }

        // Introuvables.
        _summary.Children.Add(Heading(L.F("Introuvables : {0}", missing.Count)));
        _summary.Children.Add(new TextBlock
        {
            Text = L.T("Introuvable : le disque est branché, mais le fichier n'est plus à son chemin et n'a pas encore été retrouvé. Cherchez-le d'abord : une photo retrouvée passe à « Déplacée » et garde toute sa fiche."),
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.7,
        });
        if (missing.Count == 0)
        {
            _summary.Children.Add(new TextBlock { Text = L.T("Aucune photo introuvable."), Opacity = 0.7 });
            return;
        }
        _summary.Children.Add(new WrapPanel
        {
            ItemSpacing = 8, LineSpacing = 8,
            Children =
            {
                Action(L.T("Afficher dans la liste"), () => Show(missing, L.T("introuvables"))),
                Action(L.T("Chercher dans les dossiers de photos"), () => SearchMovedAsync(missing,
                    _main.Settings.EffectivePhotoFolders.Select(f => f.Path).ToList()), accent: true),
                Action(L.T("Chercher dans un autre dossier…"), async () =>
                {
                    var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = L.T("Où chercher les fichiers déplacés ?") });
                    if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } folder) await SearchMovedAsync(missing, [folder]);
                }),
                // 2.7 : tout un dossier a changé de place (disque renommé, autre ordinateur) : table de correspondance.
                Action(L.T("Emplacements des photos…"), () =>
                {
                    new LocationMappingWindow(_main).Show(this);
                    return Task.CompletedTask;
                }),
                Action(L.T("Mettre les introuvables à la corbeille…"), () => ForgetAsync(missing)),
            },
        });
    }

    /// <summary>Photos en ligne regroupées par disque externe.</summary>
    private List<(string Root, IReadOnlyList<long> Ids)> OnlineExternalVolumes(HashSet<long> online)
    {
        using var db = new Core.Storage.PhotoDatabase(_main.DatabasePath);
        return db.GetFileRows()
            .Where(r => online.Contains(r.Id))
            .Select(r => (r.Id, Root: VolumeInfo.ExternalRootOf(r.Path)))
            .Where(r => r.Root is not null)
            .GroupBy(r => r.Root!, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (g.Key, (IReadOnlyList<long>)g.Select(r => r.Id).ToList()))
            .ToList();
    }

    private static Control Row(string text, Control action) => new DockPanel
    {
        Children =
        {
            new Border { [DockPanel.DockProperty] = Dock.Right, Child = action },
            new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap },
        },
    };

    private Task Show(IReadOnlyList<long> ids, string note)
    {
        _main.ShowPhotos(ids, note);
        return Task.CompletedTask;
    }

    private async Task SearchMovedAsync(IReadOnlyList<long> missing, IReadOnlyList<string> folders)
    {
        if (folders.Count == 0)
        {
            _info.Text = L.T("Aucun dossier de photos n'est réglé : choisissez un dossier.");
            return;
        }
        _searchCts?.Cancel();
        var cts = _searchCts = new CancellationTokenSource();
        _movedPanel.Children.Clear();
        var stop = new Button { Content = L.T("Arrêter") };
        stop.Click += (_, _) => cts.Cancel();
        var progressText = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12, Opacity = 0.75 };
        _movedPanel.Children.Add(Heading(L.T("Recherche des fichiers déplacés…")));
        _movedPanel.Children.Add(progressText);
        _movedPanel.Children.Add(stop);
        var progress = new Progress<string>(p => progressText.Text = p);
        try
        {
            _moved = await _main.FindMovedFilesAsync(missing, folders, progress, cts.Token);
        }
        catch (OperationCanceledException)
        {
            _movedPanel.Children.Clear();
            _info.Text = L.T("Recherche arrêtée.");
            return;
        }
        _movedPanel.Children.Clear();
        if (_moved.Count == 0)
        {
            _info.Text = L.T("Aucun des fichiers introuvables n'a été retrouvé dans ce(s) dossier(s) (ni par le nom, la taille et la date, ni par l'image, ni par le contenu).");
            return;
        }
        _info.Text = string.Empty;
        _main.MarkMoved(_moved);
        Fill();
        ShowMoved();
    }

    /// <summary>Photos « Déplacée » : ancien et nouveau chemin, et le bouton pour les relier.</summary>
    private void ShowMoved()
    {
        _movedPanel.Children.Clear();
        _movedPanel.Children.Add(Heading(L.F("{0} fichier(s) retrouvé(s)", _moved.Count)));
        _movedChecks.Clear();
        foreach (var m in _moved.Take(200))
        {
            // 2.7 : une photo reconnue seulement à l'image (fichier différent) n'est pas cochée : à vérifier.
            var check = new CheckBox
            {
                IsChecked = m.Match != MovedMatch.Visual,
                Content = new TextBlock
                {
                    Text = m.OldPath + "\n→ " + m.NewPath + "\n(" + m.MatchLabel + ")",
                    FontSize = 12, TextWrapping = TextWrapping.Wrap,
                },
            };
            _movedChecks.Add((check, m));
            _movedPanel.Children.Add(check);
        }
        if (_moved.Count > 200) _movedPanel.Children.Add(new TextBlock { Text = L.F("… et {0} autre(s).", _moved.Count - 200), FontSize = 12 });
        _movedPanel.Children.Add(Action(L.T("Relier à leur nouvel emplacement…"), RelinkAsync, accent: true));
    }

    private readonly List<(CheckBox Check, MovedFile File)> _movedChecks = [];

    private async Task RelinkAsync()
    {
        var chosen = _movedChecks.Count == 0 ? _moved
            : _movedChecks.Where(c => c.Check.IsChecked == true).Select(c => c.File).Concat(_moved.Skip(200)).ToList();
        if (chosen.Count == 0) return;
        var choice = await new RedescribeWindow(L.T("Relier les photos"),
            L.F("Relier {0} photo(s) à leur nouvel emplacement ?", chosen.Count),
            L.T("Seuls les chemins enregistrés dans la base changent : les fiches, descriptions, mots-clés, visages et séries sont gardés. Aucun fichier n'est déplacé ni modifié."),
            string.Empty, 0, L.T("Relier"), L.T("Relier"), L.T("Relier")).ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        var done = _main.RelinkMoved(chosen);
        _info.Text = L.F("{0} photo(s) reliée(s).", done);
        await CheckAsync();
    }

    private async Task ForgetAsync(IReadOnlyList<long> missing)
    {
        var choice = await new RedescribeWindow(L.T("Mettre à la corbeille"),
            L.F("Mettre {0} photo(s) introuvable(s) à la corbeille ?", missing.Count),
            L.F("Elles quittent la liste, mais leurs fiches (descriptions, corrections, mots-clés, visages, séries) restent restaurables pendant {0} jours depuis Fichier › Corbeille. Aucun fichier n'est touché. Cherchez d'abord les fichiers déplacés si possible.", _main.Settings.EffectiveTrashRetentionDays),
            string.Empty, 0, L.T("Mettre à la corbeille"), L.T("Mettre à la corbeille"), L.T("Mettre à la corbeille")).ShowDialog<RedescribeChoice>(this);
        if (choice == RedescribeChoice.Cancel) return;
        _main.ForgetPhotos(missing);
        await CheckAsync();
    }
}
