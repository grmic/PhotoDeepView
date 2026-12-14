using System.Globalization;
using PhotoDeepView.Core.ColorAnalysis;
using PhotoDeepView.Core.Models;
using PhotoDeepView.Core.Storage;
using PhotoDeepView.Core.Timeline;

namespace PhotoDeepView.Core.Tests;

/// <summary>v1.8 : couleurs dominantes, recherche par couleur et frise chronologique.</summary>
public class ColorAndTimelineTests
{
    /// <summary>Image de deux bandes : <paramref name="topShare"/> de la hauteur dans la première couleur.</summary>
    private static byte[] Bands(int width, int height, (byte R, byte G, byte B) top, (byte R, byte G, byte B) bottom, double topShare)
    {
        var rgb = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            var c = y < height * topShare ? top : bottom;
            for (var x = 0; x < width; x++)
            {
                var i = 3 * (y * width + x);
                // Un peu de bruit, comme dans une vraie photo.
                var noise = (byte)((x * 7 + y * 13) % 9);
                rgb[i] = (byte)Math.Min(255, c.R + noise);
                rgb[i + 1] = (byte)Math.Min(255, c.G + noise);
                rgb[i + 2] = (byte)Math.Min(255, c.B + noise);
            }
        }
        return rgb;
    }

    [Fact]
    public void Dominant_colors_follow_the_share_of_each_color_in_the_image()
    {
        var colors = DominantColors.FromRgb(Bands(64, 64, (30, 80, 170), (230, 130, 40), 0.7), 64, 64);
        Assert.Equal(2, colors.Count);
        Assert.True(colors[0].B > colors[0].R, colors[0].Hex);      // le bleu domine
        Assert.InRange(colors[0].Share, 0.65, 0.75);
        Assert.True(colors[1].R > colors[1].B, colors[1].Hex);      // puis l'orange
        Assert.InRange(colors[0].Share + colors[1].Share, 0.99, 1.01);

        var stored = DominantColors.Serialize(colors);
        Assert.Equal(colors.Select(c => c.Hex), DominantColors.Parse(stored).Select(c => c.Hex));
        Assert.Empty(DominantColors.Parse("n'importe quoi;ZZZZZZ:0.4"));
        Assert.Equal("#E8822A", DominantColors.ParseHex("e8822a")!.Value.Hex);
        Assert.Null(DominantColors.ParseHex("#12345"));
    }

    [Fact]
    public void Color_search_ranks_photos_by_the_share_of_a_close_color()
    {
        var blue = new DominantColor(40, 90, 170, 0.6);
        var orange = new DominantColor(232, 130, 42, 0.4);
        IReadOnlyList<(long, IReadOnlyList<DominantColor>)> photos =
        [
            (1, [blue, orange]),
            (2, [orange with { Share = 0.9 }, blue with { Share = 0.1 }]),
            (3, [new DominantColor(20, 20, 20, 1)]),
        ];
        var found = ColorSearch.Find(photos, DominantColors.ParseHex("#2F5DA8")!.Value);
        Assert.Equal([1L, 2], found.Select(f => f.Id));
        Assert.True(found[0].Share > found[1].Share);
        Assert.Equal([2L, 1], ColorSearch.Find(photos, DominantColors.ParseHex("#E8822A")!.Value).Select(f => f.Id));
        Assert.Equal([3L], ColorSearch.Find(photos, DominantColors.ParseHex("#141414")!.Value).Select(f => f.Id));
        Assert.True(new Lab(50, 0, 0).DistanceTo(Lab.FromRgb(119, 119, 119)) < 2);
    }

    [Fact]
    public void Dominant_colors_are_stored_with_the_fingerprint_and_missing_ones_are_completed()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var id = db.UpsertPhoto(new PhotoRecord { Path = "/p/a.jpg", Sha256 = "a", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
        Assert.Contains(id, db.IdsWithoutFingerprint());
        db.SetFingerprint(id, new Duplicates.VisualFingerprint(42, 1) { Signature = new float[Similarity.ImageSignature.Length] });
        Assert.False(db.HasFingerprint(id));            // il manque les couleurs : la photo sera complétée
        Assert.Equal(1, db.CountWithoutDominantColors());
        db.SetFingerprint(id, new Duplicates.VisualFingerprint(42, 1) { Colors = [new DominantColor(10, 20, 30, 1)] });
        Assert.True(db.HasFingerprint(id));
        Assert.Equal("#0A141E", db.GetDominantColors(id).Single().Hex);
        Assert.Single(db.GetDominantColors());
        Assert.DoesNotContain(id, db.IdsWithoutFingerprint());
    }

    [Fact]
    public void Timeline_counts_photos_per_year_month_and_day_and_keeps_empty_periods()
    {
        DateTimeOffset At(int y, int m, int d, int h = 12) => new(y, m, d, h, 0, 0, TimeSpan.FromHours(2));
        IReadOnlyList<(long Id, DateTimeOffset? TakenAt)> photos =
        [
            (1, At(2021, 3, 14)), (2, At(2021, 3, 14, 23)), (3, At(2021, 7, 1)), (4, At(2023, 12, 31, 23)), (5, null),
        ];
        var years = TimelineBuilder.Build(photos.Select(p => p.TakenAt), TimelineLevel.Years);
        Assert.Equal([2021, 2022, 2023], years.Select(b => b.Year));
        Assert.Equal([3, 0, 1], years.Select(b => b.Count));

        var months = TimelineBuilder.Build(photos.Select(p => p.TakenAt), TimelineLevel.Months, 2021);
        Assert.Equal(12, months.Count);
        Assert.Equal(2, months[2].Count);
        Assert.Equal(1, months[6].Count);
        Assert.Equal("mars", months[2].ShortLabel(CultureInfo.GetCultureInfo("fr")));
        Assert.Equal("Mar", months[2].ShortLabel(CultureInfo.GetCultureInfo("en")));

        var days = TimelineBuilder.Build(photos.Select(p => p.TakenAt), TimelineLevel.Days, 2021, 3);
        Assert.Equal(31, days.Count);
        Assert.Equal(2, days[13].Count);   // 23 h, heure de l'appareil : toujours le 14
        Assert.Equal([1L, 2], TimelineBuilder.PhotosIn(photos, days[13]));
        Assert.Equal([4L], TimelineBuilder.PhotosIn(photos, years[2]));
        Assert.Empty(TimelineBuilder.Build([null], TimelineLevel.Years));
    }

    [Fact]
    public void Taken_dates_come_from_the_database()
    {
        using var tmp = new TempFolder();
        using var db = new PhotoDatabase(Path.Combine(tmp.Path, "pdv.db"));
        var taken = new DateTimeOffset(2024, 5, 1, 8, 30, 0, TimeSpan.FromHours(2));
        var a = db.UpsertPhoto(new PhotoRecord { Path = "/p/a.jpg", Sha256 = "a", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch, TakenAt = taken });
        var b = db.UpsertPhoto(new PhotoRecord { Path = "/p/b.jpg", Sha256 = "b", SizeBytes = 1, ModifiedUtc = DateTimeOffset.UnixEpoch });
        var dates = db.GetTakenDates().ToDictionary(d => d.Id, d => d.TakenAt);
        Assert.Equal(taken, dates[a]);
        Assert.Null(dates[b]);
    }
}
