using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using PhotoDeepView.Core.Diagnostics;
using PhotoDeepView.Core.Imaging;
using PhotoDeepView.Core.Localization;

namespace PhotoDeepView.Core.Vision;

/// <summary>Nature d'un échec d'appel au serveur d'IA.</summary>
public enum FailureKind
{
    /// <summary>Erreur qui se reproduirait (modèle introuvable, clé refusée, réponse illisible) : pas de nouvelle tentative.</summary>
    Permanent,

    /// <summary>Serveur injoignable (arrêté, en veille, réseau coupé) : attendre son retour.</summary>
    ServerDown,

    /// <summary>Délai dépassé : le serveur est-il encore là, ou le modèle seulement lent ?</summary>
    Timeout,

    /// <summary>Serveur occupé ou erreur passagère (429, 5xx) : quelques nouvelles tentatives.</summary>
    Busy,
}

/// <summary>Règles de reconnexion.</summary>
/// <param name="MaxServerWait">Attente maximale d'un serveur injoignable avant d'abandonner.</param>
/// <param name="Backoff">Intervalles entre deux contrôles du serveur ; le dernier se répète.</param>
/// <param name="BusyRetries">Nouvelles tentatives quand le serveur est occupé.</param>
/// <param name="BusyDelay">Attente avant la première de ces tentatives (doublée ensuite).</param>
public sealed record ResiliencePolicy(TimeSpan MaxServerWait, IReadOnlyList<TimeSpan> Backoff, int BusyRetries, TimeSpan BusyDelay)
{
    /// <summary>Tâches de fond (indexation…) : attendre le retour du serveur jusqu'à <paramref name="maxServerWait"/>.</summary>
    public static ResiliencePolicy Background(TimeSpan maxServerWait) => new(maxServerWait,
        [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(2)],
        BusyRetries: 2, BusyDelay: TimeSpan.FromSeconds(5));

    /// <summary>Demandes de l'utilisateur (recherche, chat) : une courte tentative, il attend la réponse.</summary>
    public static ResiliencePolicy Interactive { get; } = new(TimeSpan.FromSeconds(12),
        [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)], BusyRetries: 1, BusyDelay: TimeSpan.FromSeconds(2));

    /// <summary>Attente par défaut des tâches de fond (Paramètres › IA).</summary>
    public const int DefaultMaxServerWaitMinutes = 30;

    public TimeSpan DelayFor(int attempt) => Backoff[Math.Clamp(attempt - 1, 0, Backoff.Count - 1)];
}

/// <summary>
/// Reconnexion automatique (2.1) : si le serveur d'IA ne répond plus (LM Studio fermé, ordinateur en veille, réseau
/// coupé), la demande n'échoue pas tout de suite. Le client contrôle le serveur à intervalles croissants (liste des
/// modèles, une requête légère) et renvoie la demande dès qu'il répond, jusqu'à l'attente maximale permise.
/// Un serveur occupé (429, 5xx) a droit à quelques nouvelles tentatives ; une erreur permanente remonte tout de suite.
/// </summary>
public sealed class ResilientVisionClient : IVisionClient, IServerAware
{
    private readonly IVisionClient _inner;
    private readonly Func<CancellationToken, Task> _healthCheck;
    private readonly ResiliencePolicy _policy;
    private readonly ServerHealth _health;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<DateTimeOffset> _now;
    private int _waiting;

    /// <param name="healthCheck">Contrôle léger du serveur : lève une exception s'il ne répond pas.</param>
    public ResilientVisionClient(IVisionClient inner, string server, Func<CancellationToken, Task> healthCheck, ResiliencePolicy policy,
        ServerHealth? health = null, Func<TimeSpan, CancellationToken, Task>? delay = null, Func<DateTimeOffset>? now = null)
    {
        _inner = inner;
        Server = server;
        _healthCheck = healthCheck;
        _policy = policy;
        _health = health ?? ServerHealth.Shared;
        _delay = delay ?? Task.Delay;
        _now = now ?? (() => DateTimeOffset.Now);
    }

    public string Server { get; }

    public bool IsWaitingForServer => Volatile.Read(ref _waiting) > 0;

    public Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, CancellationToken cancellationToken = default) =>
        ChatAsync(image, turns, null, cancellationToken);

    public async Task<string> ChatAsync(PreparedImage? image, IReadOnlyList<ChatTurn> turns, ChatOptions? options,
        CancellationToken cancellationToken = default)
    {
        var busyRetries = 0;
        DateTimeOffset? downSince = null;
        while (true)
        {
            Exception failure;
            try
            {
                return await _inner.ChatAsync(image, turns, options, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested && Classify(ex) != FailureKind.Permanent)
            {
                failure = ex;
            }

            var kind = Classify(failure);
            if (kind == FailureKind.Busy)
            {
                if (busyRetries >= _policy.BusyRetries) throw failure.Rethrow();
                busyRetries++;
                ErrorLog.Note("ATTENTION", L.T("Serveur d'IA occupé"), Server,
                    L.F("{0} Nouvelle tentative {1} sur {2}.", ErrorText.Short(failure), busyRetries, _policy.BusyRetries));
                await _delay(_policy.BusyDelay * Math.Pow(2, busyRetries - 1), cancellationToken).ConfigureAwait(false);
                continue;
            }
            // Délai dépassé avec un serveur qui répond : le modèle est trop lent pour cette photo, inutile d'insister.
            if (kind == FailureKind.Timeout && await IsHealthyAsync(cancellationToken).ConfigureAwait(false)) throw failure.Rethrow();

            downSince ??= _now();
            await WaitForServerAsync(failure, downSince.Value, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Attend le retour du serveur ; lève <see cref="ServerUnavailableException"/> après l'attente maximale.</summary>
    private async Task WaitForServerAsync(Exception failure, DateTimeOffset downSince, CancellationToken cancellationToken)
    {
        var cause = ErrorText.Short(failure);
        Interlocked.Increment(ref _waiting);
        try
        {
            ErrorLog.Shared?.Write("ATTENTION", L.T("Serveur d'IA injoignable"), Server,
                L.T("Attente du retour du serveur, avec des contrôles espacés."), failure);
            for (var attempt = 1; ; attempt++)
            {
                var delay = _policy.DelayFor(attempt);
                var now = _now();
                if (now + delay - downSince > _policy.MaxServerWait)
                {
                    var waited = now - downSince;
                    _health.Report(new ServerStatus(Server, ServerState.Ok, string.Empty, 0, null, null));
                    var unavailable = new ServerUnavailableException(Server, waited, failure);
                    ErrorLog.Report(L.T("Serveur d'IA injoignable"), unavailable, Server);
                    throw unavailable;
                }
                _health.Report(new ServerStatus(Server, ServerState.Waiting, cause, attempt, now + delay, downSince));
                await _delay(delay, cancellationToken).ConfigureAwait(false);
                if (await IsHealthyAsync(cancellationToken).ConfigureAwait(false))
                {
                    _health.Report(new ServerStatus(Server, ServerState.Ok, string.Empty, 0, null, null));
                    ErrorLog.Note("INFO", L.T("Serveur d'IA reconnecté"), Server,
                        L.F("Le serveur répond à nouveau après {0} s.", (int)(_now() - downSince).TotalSeconds));
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _health.Report(new ServerStatus(Server, ServerState.Ok, string.Empty, 0, null, null));
            throw;
        }
        finally
        {
            Interlocked.Decrement(ref _waiting);
        }
    }

    private async Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await _healthCheck(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Nature d'un échec : faut-il réessayer, attendre le serveur, ou abandonner ?</summary>
    public static FailureKind Classify(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: null } => FailureKind.ServerDown,
        HttpRequestException { StatusCode: HttpStatusCode.RequestTimeout } => FailureKind.Timeout,
        HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout } => FailureKind.Busy,
        HttpRequestException => FailureKind.Permanent,
        OperationCanceledException or TimeoutException => FailureKind.Timeout,
        SocketException or IOException => FailureKind.ServerDown,
        _ => FailureKind.Permanent,
    };
}

internal static class ExceptionRethrow
{
    /// <summary>Relance l'exception d'origine avec sa pile d'appels.</summary>
    public static Exception Rethrow(this Exception ex)
    {
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw();
        return ex;
    }
}
