using PhotoDeepView.Core.Scanning;

namespace PhotoDeepView.Core.Tests;

public class PhotoScannerTests
{
    [Fact]
    public void Scan_finds_supported_images_recursively_and_ignores_other_files()
    {
        using var tmp = new TempFolder();
        tmp.File("a.jpg");
        tmp.File("b.CR3");
        tmp.File("notes.txt");
        tmp.File("2024/vacances/c.HEIC");

        var found = new PhotoScanner().Scan(tmp.Path, TestContext.Current.CancellationToken).Select(Path.GetFileName).Order().ToList();

        Assert.Equal(["a.jpg", "b.CR3", "c.HEIC"], found);
    }

    [Fact]
    public void Scan_can_ignore_subfolders()
    {
        using var tmp = new TempFolder();
        tmp.File("a.jpg");
        tmp.File("2024/vacances/c.HEIC");

        var found = new PhotoScanner(includeSubfolders: false).Scan(tmp.Path, TestContext.Current.CancellationToken)
            .Select(Path.GetFileName).ToList();

        Assert.Equal(["a.jpg"], found);
    }

    [Fact]
    public void Scan_throws_for_missing_folder() =>
        Assert.Throws<DirectoryNotFoundException>(() => new PhotoScanner().Scan("/nope/does-not-exist", TestContext.Current.CancellationToken).ToList());
}
