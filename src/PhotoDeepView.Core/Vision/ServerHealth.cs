using System.Collections.Concurrent;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Vision;

public enum ServerState
{
    /// <summary>Le serveur répond.</summary>
    Ok,

    /// <summary>Serveur injoignable : PhotoDeepView attend son retour et réessaie à intervalles croissants.</summary>
    Waiting,
}

/// <summary>État d'un serveur d'IA, pour l'interface.</summary>
/// <param name="Server">Adresse du serveur (hôte:port).</param>
/// <param name="Cause">Cause courte de la panne (vide si le serveur répond).</param>
/// <param name="Attempt">Nombre de contrôles déjà faits pendant la panne.</param>
/// <param name="NextCheck">Prochain contrôle (null si le serveur répond).</param>
/// <param name="DownSince">Début de la panne (null si le serveur répond).</param>
public sealed record ServerStatus(string Server, ServerState State, string Cause, int Attempt, DateTimeOffset? NextCheck, DateTimeOffset? DownSince);

/// <summary>Suivi de l'état des serveurs d'IA, partagé par toutes les tâches (bandeau de l'indexation).</summary>
public sealed class ServerHealth
{
    private readonly ConcurrentDictionary<string, ServerStatus> _servers = new(StringComparer.OrdinalIgnoreCase);

    public static ServerHealth Shared { get; } = new();

    /// <summary>Changement d'état d'un serveur (appelé sur le fil de la tâche : repasser sur le fil de l'interface).</summary>
    public event Action<ServerStatus>? Changed;

    public void Report(ServerStatus status)
    {
        var previous = _servers.TryGetValue(status.Server, out var p) ? p : null;
        _servers[status.Server] = status;
        if (previous != status) Changed?.Invoke(status);
    }

    /// <summary>Serveurs en panne, dont PhotoDeepView attend le retour.</summary>
    public IReadOnlyList<ServerStatus> Waiting => _servers.Values.Where(s => s.State == ServerState.Waiting).OrderBy(s => s.Server).ToList();

    /// <summary>Ligne du bandeau pour un serveur en panne : cause, durée, prochain contrôle.</summary>
    public static string Describe(ServerStatus status, DateTimeOffset now)
    {
        if (status.State == ServerState.Ok) return L.F("Serveur d'IA {0} : reconnecté.", status.Server);
        var minutes = status.DownSince is { } since ? (int)Math.Floor((now - since).TotalMinutes) : 0;
        var seconds = status.NextCheck is { } next ? Math.Max(0, (int)Math.Ceiling((next - now).TotalSeconds)) : 0;
        return L.F("Serveur d'IA {0} injoignable depuis {1} min ({2}). Nouveau contrôle dans {3} s, essai {4}.",
            status.Server, minutes, status.Cause, seconds, status.Attempt);
    }
}

/// <summary>
/// Le serveur d'IA n'a pas répondu pendant toute l'attente permise (Paramètres) : la photo en cours n'est pas comptée
/// en erreur, elle est reprise par un autre serveur ou à la prochaine indexation.
/// </summary>
public sealed class ServerUnavailableException(string server, string message, Exception? inner) : Exception(message, inner)
{
    public ServerUnavailableException(string server, TimeSpan waited, Exception? inner)
        : this(server, L.F("Serveur d'IA {0} injoignable depuis {1} min : PhotoDeepView a cessé de l'attendre. Les photos restantes seront traitées à la prochaine indexation.",
            server, Math.Max(1, (int)Math.Round(waited.TotalMinutes))), inner)
    {
    }

    public string Server { get; } = server;
}

/// <summary>Client qui sait si son serveur est en panne (pour confier sa photo à un autre serveur).</summary>
public interface IServerAware
{
    bool IsWaitingForServer { get; }
}
