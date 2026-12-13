using PhotoDeepView.Core.Metadata;
using PhotoDeepView.Core.Models;

namespace PhotoDeepView.Core.Tests;

public class MetadataQueryTests
{
    private static readonly MetadataEntry[] Entries =
    [
        new("Exif IFD0", "Model", "X-T5"),
        new("Exif SubIFD", "ISO Speed Ratings", "800"),
        new("Exif SubIFD", "Exposure Time", "1/250 sec"),
        new("XMP", "Créateur", "Micg"),
        new("GPS", "GPS Latitude", "46° 12' 0\""),
        new("Exif SubIFD", "Focal Length", "100 mm"),
        new("Exif SubIFD", "Lens Model", "XF16-55mm"),
        new("IPTC", "Keywords", null),
    ];

    [Fact]
    public void TextFilterIgnoresCaseAndAccentsAndSearchesAllColumns()
    {
        var byValue = MetadataQuery.Apply(Entries, "x-t5", null, MetadataSortColumn.Directory, false);
        Assert.Equal("Model", Assert.Single(byValue).Tag);

        var byTagNoAccent = MetadataQuery.Apply(Entries, "createur", null, MetadataSortColumn.Directory, false);
        Assert.Equal("XMP", Assert.Single(byTagNoAccent).Directory);

        var byGroup = MetadataQuery.Apply(Entries, "gps", null, MetadataSortColumn.Directory, false);
        Assert.Single(byGroup);
    }

    [Fact]
    public void EveryWordMustMatch()
    {
        var result = MetadataQuery.Apply(Entries, "subifd model", null, MetadataSortColumn.Tag, false);
        Assert.Equal("Lens Model", Assert.Single(result).Tag);
    }

    [Fact]
    public void GroupFilterKeepsOnlyThatGroup()
    {
        var result = MetadataQuery.Apply(Entries, null, "exif subifd", MetadataSortColumn.Tag, false);
        Assert.Equal(4, result.Count);
        Assert.All(result, e => Assert.Equal("Exif SubIFD", e.Directory));
    }

    [Fact]
    public void SortsByColumnBothWaysWithNumbersInOrder()
    {
        var tags = MetadataQuery.Apply(Entries, null, "Exif SubIFD", MetadataSortColumn.Tag, false).Select(e => e.Tag);
        Assert.Equal(["Exposure Time", "Focal Length", "ISO Speed Ratings", "Lens Model"], tags);

        var desc = MetadataQuery.Apply(Entries, null, "Exif SubIFD", MetadataSortColumn.Tag, true).Select(e => e.Tag);
        Assert.Equal(["Lens Model", "ISO Speed Ratings", "Focal Length", "Exposure Time"], desc);

        var values = MetadataQuery.Apply(
            [new("A", "a", "100"), new("A", "b", "20"), new("A", "c", "3")],
            null, null, MetadataSortColumn.Value, false).Select(e => e.Value);
        Assert.Equal(["3", "20", "100"], values);
    }

    [Fact]
    public void GroupsAreDistinctAndSorted()
    {
        Assert.Equal(["Exif IFD0", "Exif SubIFD", "GPS", "IPTC", "XMP"], MetadataQuery.Groups(Entries));
    }
}
