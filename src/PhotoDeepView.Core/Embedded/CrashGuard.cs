namespace PhotoDeepView.Core.Embedded;

/// <summary>
/// Se souvient d'un chargement de modèle qui a fermé l'application. Un petit fichier est écrit avant le chargement et effacé
/// dès que le modèle a répondu (ou échoué proprement, ou que l'application se ferme normalement) : s'il est encore là au
/// lancement suivant, c'est que l'application a planté à ce moment.
/// </summary>
public sealed class CrashGuard
{
    private readonly string _path;
    private string? _crashed;
    private bool _entered;

    public CrashGuard(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path)) _crashed = File.ReadAllText(path).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _crashed = null;
        }
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Leave();
    }

    /// <summary>Le dernier chargement de ce modèle a fermé l'application.</summary>
    public bool CrashedLoading(string modelId) => _crashed == modelId;

    public void Enter(string modelId)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, modelId);
            _entered = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Sans ce fichier, on perd seulement l'avertissement au prochain lancement.
        }
    }

    public void Leave()
    {
        if (!_entered) return;
        _entered = false;
        Delete();
    }

    /// <summary>Oublie le plantage : l'utilisateur veut réessayer.</summary>
    public void Clear()
    {
        _crashed = null;
        if (!_entered) Delete();
    }

    private void Delete()
    {
        try
        {
            File.Delete(_path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Au pire, un avertissement de trop au prochain lancement.
        }
    }
}
