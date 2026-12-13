using PhotoDeepView.Core.Platform;

namespace PhotoDeepView.Core.Tests;

/// <summary>Clic droit › Afficher dans le dossier, Ouvrir le fichier : la bonne commande sur chaque système, sans shell.</summary>
public class FileLauncherTests
{
    [Fact]
    public void Reveal_selects_the_file_in_finder_or_explorer()
    {
        var mac = FileLauncher.RevealCommand("/Photos/été 2026/a b.jpg", FileLauncher.Os.MacOS);
        Assert.Equal("open", mac.FileName);
        Assert.Equal(["-R", "/Photos/été 2026/a b.jpg"], mac.ArgumentList);
        Assert.False(mac.UseShellExecute);

        var win = FileLauncher.RevealCommand(@"D:\Photos\été 2026\a b.jpg", FileLauncher.Os.Windows);
        Assert.Equal("explorer.exe", win.FileName);
        Assert.Equal("/select,\"D:\\Photos\\été 2026\\a b.jpg\"", win.Arguments);
    }

    [Fact]
    public void Open_uses_the_default_application()
    {
        var mac = FileLauncher.OpenCommand("/Photos/a.NEF", FileLauncher.Os.MacOS);
        Assert.Equal(["/Photos/a.NEF"], mac.ArgumentList);
        var win = FileLauncher.OpenCommand(@"D:\Photos\a.NEF", FileLauncher.Os.Windows);
        Assert.Equal(@"D:\Photos\a.NEF", win.FileName);
        Assert.True(win.UseShellExecute);
    }

    [Fact]
    public void A_missing_file_is_reported_and_nothing_is_launched()
    {
        var missing = Path.Combine(Path.GetTempPath(), "pdv-absent-" + Guid.NewGuid().ToString("N"), "x.jpg");
        Assert.StartsWith("Fichier introuvable", FileLauncher.Open(missing));
        Assert.StartsWith("Fichier introuvable", FileLauncher.Reveal(missing));
    }
}
