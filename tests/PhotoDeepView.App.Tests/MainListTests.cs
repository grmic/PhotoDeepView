using Avalonia.VisualTree;
using PhotoDeepView.App.ViewModels;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;

namespace PhotoDeepView.App.Tests;

/// <summary>
/// Liste et grille de la fenêtre principale, sur la vraie fenêtre. Chaque test reprend un bogue signalé, pour qu'il ne
/// revienne pas : 2.10.14 (vignettes qui n'arrivent plus au défilement), 2.10.15 (liste figée pendant l'indexation),
/// 2.11 (liste limitée aux 2000 dernières photos indexées : le défilement ne montrait jamais rien d'autre).
/// </summary>
public class MainListTests
{
    private static void WithWindow(Action<(Views.MainWindow Window, MainViewModel Vm, Avalonia.Controls.ListBox List, Avalonia.Controls.ScrollViewer Scroll)> test)
    {
        Ui.Run(() =>
        {
            var ui = Ui.Open();
            try
            {
                test(ui);
            }
            finally
            {
                ui.Window.Close();
                Ui.Pump(200);
            }
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Scrolling_reaches_every_photo_of_the_database_in_list_and_grid(bool grid)
    {
        Ui.NewDatabase(2600, grid: grid);
        WithWindow(ui =>
        {
            Assert.Equal(grid, ui.Vm.IsGridView);
            // Toute la base, pas seulement 2000 photos.
            Assert.Equal(2600, ui.Vm.Results.Count);
            var first = Ui.ShownRows(ui.List).Select(r => r.FileName).ToList();
            Assert.Contains("IMG_2599.jpg", first); // la plus récente en tête (date du fichier, sans date de prise de vue)

            // Au milieu : d'autres photos qu'au début (« la liste semblait figée »).
            Ui.ScrollTo(ui.Scroll, ui.Scroll.Extent.Height / 2);
            var middle = Ui.ShownRows(ui.List).Select(r => r.FileName).ToList();
            Assert.NotEmpty(middle);
            Assert.Empty(middle.Intersect(first));

            // Tout en bas : la plus ancienne photo, au-delà des 2000 premières.
            Ui.ScrollTo(ui.Scroll, ui.Scroll.Extent.Height);
            Assert.Contains("IMG_0000.jpg", Ui.ShownRows(ui.List).Select(r => r.FileName));

            // Les fiches ne sont lues que pour les lignes affichées (paquets de 200), pas pour toute la base.
            var loaded = ui.Vm.Results.Count(r => r.IsPhotoLoaded);
            Assert.InRange(loaded, 1, 6 * PhotoBatch.Size);
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Thumbnails_of_the_rows_shown_after_scrolling_are_loaded(bool grid)
    {
        Ui.NewDatabase(400, realFiles: true, grid: grid);
        WithWindow(ui =>
        {
            Assert.True(Ui.PumpUntil(() => Ui.ShownRows(ui.List).All(r => r.HasThumbnail)), "vignettes du début");
            Ui.ScrollTo(ui.Scroll, ui.Scroll.Extent.Height * 0.4);
            Ui.ScrollTo(ui.Scroll, ui.Scroll.Extent.Height * 0.8);
            var shown = Ui.ShownRows(ui.List);
            Assert.NotEmpty(shown);
            Assert.True(Ui.PumpUntil(() => shown.All(r => r.HasThumbnail)), "vignettes après défilement");
            // Les lignes seulement survolées ne sont pas toutes calculées : on ne lit pas toute la base sur le disque.
            Assert.True(ui.Vm.Results.Count(r => r.HasThumbnail) < ui.Vm.Results.Count);
        });
    }

    [Fact]
    public void The_order_can_be_changed_and_is_remembered()
    {
        Ui.NewDatabase(30);
        WithWindow(ui =>
        {
            Assert.Equal(ResultsOrder.TakenDesc, ui.Vm.SelectedOrder.Order);
            Assert.Equal("IMG_0029.jpg", ui.Vm.Results[0].FileName);

            ui.Vm.SelectedOrder = ui.Vm.OrderOptions.Single(o => o.Order == ResultsOrder.Folder);
            Ui.Pump();
            Assert.Equal("IMG_0000.jpg", ui.Vm.Results[0].FileName);
            Assert.Equal("IMG_0029.jpg", ui.Vm.Results[^1].FileName);
            Assert.Equal(ResultsOrder.Folder, ui.Vm.SettingsStore.Load().ResultsOrder);

            // Une recherche garde l'ordre choisi.
            ui.Vm.SearchText = "IMG_001";
            Ui.PumpUntil(() => ui.Vm.Results.Count == 10);
            Assert.Equal(Enumerable.Range(10, 10).Select(i => $"IMG_{i:0000}.jpg"), ui.Vm.Results.Select(r => r.FileName));
        });
    }

    [Fact]
    public void New_photos_appear_during_indexing_without_losing_the_selection_or_an_edit_in_progress()
    {
        var dbPath = Ui.NewDatabase(12);
        WithWindow(ui =>
        {
            ui.Vm.SelectedItem = ui.Vm.Results[3];
            Ui.Pump(500);
            var selectedId = ui.Vm.SelectedItem.PhotoId;
            ui.Vm.Detail.Description = "modification en cours";

            // 120 photos indexées d'un coup, « Figer la vue » décochée.
            using (var db = new PhotoDatabase(dbPath))
            {
                for (var i = 100; i < 220; i++)
                {
                    var id = db.UpsertPhoto(new PhotoRecord
                    {
                        Path = Path.Combine(Path.GetDirectoryName(dbPath)!, "photos", $"NEW_{i}.jpg"),
                        Sha256 = (10_000 + i).ToString("x64"),
                        ModifiedUtc = DateTimeOffset.UtcNow,
                    });
                    ui.Vm.ShowIndexedPhoto(id);
                }
            }
            var flush = ui.Vm.FlushIndexedPhotosAsync();
            Assert.True(Ui.PumpUntil(() => flush.IsCompleted)); // jamais .Result sur le fil de l'interface : il attendrait sans fin
            Assert.False(ui.Vm.HasPendingNew); // pas de bandeau « N nouvelles images » sans « Figer la vue »
            ui.Vm.RefreshKeepingSelection(); // ce que fait le rafraîchissement automatique (au plus toutes les 10 s)
            Ui.Pump();

            Assert.Equal(132, ui.Vm.Results.Count);
            Assert.Equal(selectedId, ui.Vm.SelectedItem?.PhotoId);
            Assert.Equal("modification en cours", ui.Vm.Detail.Description);

            // « Figer la vue » cochée : les nouvelles photos attendent un clic.
            ui.Vm.FreezeResults = true;
            using (var db = new PhotoDatabase(dbPath))
            {
                var id = db.UpsertPhoto(new PhotoRecord
                {
                    Path = Path.Combine(Path.GetDirectoryName(dbPath)!, "photos", "LATE.jpg"),
                    Sha256 = 99_999.ToString("x64"),
                    ModifiedUtc = DateTimeOffset.UtcNow,
                });
                ui.Vm.ShowIndexedPhoto(id);
            }
            Assert.True(ui.Vm.HasPendingNew);
            Assert.Equal(132, ui.Vm.Results.Count);
            ui.Vm.FreezeResults = false; // décocher affiche les photos en attente
            Ui.Pump();
            Assert.Equal(133, ui.Vm.Results.Count);
            Assert.False(ui.Vm.HasPendingNew);
        });
    }

    [Fact]
    public void The_list_shows_the_information_of_the_chosen_order()
    {
        Ui.NewDatabase(30);
        WithWindow(ui =>
        {
            // 2.11.1 : sous le nom, la date de prise de vue, le dossier ou la date d'indexation selon le tri choisi.
            string? Shown()
            {
                var row = ui.List.GetRealizedContainers().First(c => c.IsVisible && c.DataContext == ui.Vm.Results[0]);
                var texts = row.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>()
                    .Where(t => t.Name is "TakenInfoText" or "FolderInfoText" or "IndexedInfoText" && t.IsEffectivelyVisible).ToList();
                return Assert.Single(texts).Text;
            }

            var first = ui.Vm.Results[0];
            Assert.Equal(first.TakenInfo, Shown());
            Assert.Contains("2024", first.TakenInfo);

            ui.Vm.SelectedOrder = ui.Vm.OrderOptions.Single(o => o.Order == ResultsOrder.Folder);
            Ui.Pump();
            Assert.Equal(ui.Vm.Results[0].FolderInfo, Shown());
            Assert.EndsWith("photos", ui.Vm.Results[0].FolderInfo);

            ui.Vm.SelectedOrder = ui.Vm.OrderOptions.Single(o => o.Order == ResultsOrder.IndexedDesc);
            Ui.Pump();
            Assert.Equal(ui.Vm.Results[0].IndexedInfo, Shown());
            Assert.Contains(DateTime.Now.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), ui.Vm.Results[0].IndexedInfo);
        });
    }
}
