namespace PhotoDeepView.Core.Tests;

/// <summary>Dossier temporaire supprimé à la fin du test.</summary>
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("pdv-tests-").FullName;

    public string File(string relative, byte[]? content = null)
    {
        var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, relative)); // séparateurs natifs (Windows)
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        System.IO.File.WriteAllBytes(full, content ?? [1, 2, 3]);
        return full;
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
    }

    /// <summary>PNG valide de 1×1 pixel.</summary>
    public static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
}
