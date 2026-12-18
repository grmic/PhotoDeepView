using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using PhotoDeepView.Core.Localization;
using PhotoDeepView.Core.Vision;

namespace PhotoDeepView.Core.Diagnostics;

/// <summary>Cause courte et compréhensible d'une erreur, pour l'interface (le détail va dans le journal).</summary>
public static class ErrorText
{
    public static string Short(Exception exception)
    {
        var ex = exception is AggregateException { InnerExceptions.Count: 1 } a ? a.InnerExceptions[0] : exception;
        switch (ex)
        {
            case ServerUnavailableException:
                return ex.Message;
            case HttpRequestException { StatusCode: { } status }:
                return Http(status);
            case HttpRequestException http:
                return Socket(Find<SocketException>(http)?.SocketErrorCode, http);
            case SocketException socket:
                return Socket(socket.SocketErrorCode, socket);
            case TimeoutException:
            case OperationCanceledException:
                return L.T("Le modèle n'a pas répondu à temps.");
            case System.Text.Json.JsonException:
                return L.T("Réponse illisible du serveur d'IA.");
            case FileNotFoundException:
            case DirectoryNotFoundException:
                return L.T("Fichier introuvable : déplacé, supprimé, ou disque débranché.");
            case UnauthorizedAccessException:
                return L.T("Accès au fichier refusé par le système.");
            case ImageMagick.MagickException:
                return L.T("Image illisible ou format non pris en charge.");
            case DamagedFileException damaged:
                return damaged.Message; // 2.10.9 : message complet, sans « Erreur de lecture ou d'écriture »
            case IOException io when Find<SocketException>(io) is { } inner:
                return Socket(inner.SocketErrorCode, io);
            case IOException io:
                return L.F("Erreur de lecture ou d'écriture : {0}", io.Message);
            case Microsoft.Data.Sqlite.SqliteException sql:
                return L.F("Erreur de la base de données : {0}", sql.Message);
            default:
                return ex.Message;
        }
    }

    private static string Http(HttpStatusCode status) => (int)status switch
    {
        401 or 403 => L.F("Accès refusé par le serveur d'IA (erreur {0}) : vérifiez la clé d'API.", (int)status),
        404 => L.T("Adresse ou modèle introuvable sur le serveur d'IA (erreur 404) : vérifiez le modèle choisi dans Paramètres."),
        400 or 422 => L.F("Demande refusée par le serveur d'IA (erreur {0}) : le modèle est-il chargé, et accepte-t-il les images ?", (int)status),
        408 => L.T("Le modèle n'a pas répondu à temps."),
        429 or 502 or 503 or 504 => L.F("Serveur d'IA occupé ou surchargé (erreur {0}).", (int)status),
        >= 500 => L.F("Erreur interne du serveur d'IA (erreur {0}) : voir le journal de LM Studio ou d'Ollama.", (int)status),
        _ => L.F("Erreur du serveur d'IA (erreur {0}).", (int)status),
    };

    private static string Socket(SocketError? code, Exception ex) => code switch
    {
        SocketError.ConnectionRefused => L.T("Connexion refusée par le serveur d'IA : LM Studio ou Ollama est-il lancé, avec le serveur démarré ?"),
        SocketError.HostNotFound or SocketError.NoData => L.T("Serveur d'IA introuvable : vérifiez son adresse dans Paramètres."),
        SocketError.TimedOut or SocketError.HostUnreachable or SocketError.NetworkUnreachable or SocketError.HostDown =>
            L.T("Serveur d'IA injoignable : vérifiez le réseau et que son ordinateur est allumé et pas en veille."),
        SocketError.ConnectionReset or SocketError.ConnectionAborted or SocketError.Shutdown =>
            L.T("Connexion avec le serveur d'IA interrompue."),
        _ => L.F("Serveur d'IA injoignable : {0}", ex.Message),
    };

    private static T? Find<T>(Exception ex) where T : Exception
    {
        for (var e = ex.InnerException; e is not null; e = e.InnerException)
        {
            if (e is T found) return found;
        }
        return null;
    }
}
