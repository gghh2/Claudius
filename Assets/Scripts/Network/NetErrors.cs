using System;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Multiplayer;

/// <summary>Turns network / Unity Services exceptions into short French messages for the lobby screen.</summary>
public static class NetErrors
{
    public static string Describe(Exception e)
    {
        for (Exception x = e; x != null; x = x.InnerException)
        {
            if (x is NetFailure nf) return nf.Message;
            if (x is LobbyServiceException le)
            {
                string m = Lobby(le.Reason);
                if (m != null) return m;
            }
            if (x is SessionException se)
            {
                string m = Session(se.Error);
                if (m != null) return m;
            }
            if (x is AuthenticationException)
                return "Connexion aux services Unity impossible (authentification). Vérifie la connexion Internet.";
            if (x is RequestFailedException rf)
            {
                if (rf.ErrorCode == CommonErrorCodes.TransportError || rf.ErrorCode == CommonErrorCodes.Timeout
                    || rf.ErrorCode == CommonErrorCodes.ServiceUnavailable)
                    return "Services Unity injoignables : vérifie la connexion Internet.";
            }
            if (x is OperationCanceledException) return "Opération annulée.";
        }
        return "Erreur réseau : " + (e != null ? e.Message : "inconnue");
    }

    static string Lobby(LobbyExceptionReason reason)
    {
        switch (reason)
        {
            case LobbyExceptionReason.LobbyFull: return $"Partie pleine ({NetSession.MaxPlayers} joueurs au maximum).";
            case LobbyExceptionReason.LobbyNotFound:
            case LobbyExceptionReason.InvalidJoinCode:
            case LobbyExceptionReason.EntityNotFound: return "Aucune partie ne correspond à ce code.";
            case LobbyExceptionReason.LobbyLocked: return "Cette partie n'accepte plus de joueurs.";
            case LobbyExceptionReason.RateLimited: return "Trop de tentatives : réessaie dans quelques secondes.";
            case LobbyExceptionReason.Unauthorized:
            case LobbyExceptionReason.Forbidden: return "Accès refusé par les services Unity (projet lié à Unity Cloud ? Lobby activé ?).";
            case LobbyExceptionReason.LobbyAlreadyExists:
            case LobbyExceptionReason.LobbyConflict: return "Tu es déjà dans cette partie (même profil sur deux instances ?).";
            case LobbyExceptionReason.ServiceUnavailable:
            case LobbyExceptionReason.InternalServerError:
            case LobbyExceptionReason.GatewayTimeout:
            case LobbyExceptionReason.RequestTimeOut: return "Service de parties indisponible : réessaie plus tard.";
            default: return null;
        }
    }

    static string Session(SessionError error)
    {
        switch (error)
        {
            case SessionError.SessionNotFound:
            case SessionError.InvalidSessionIdentifier: return "Aucune partie ne correspond à ce code.";
            case SessionError.SessionDeleted: return "L'hôte a fermé la partie.";
            case SessionError.NotAuthorized:
            case SessionError.Forbidden: return "Accès refusé par les services Unity (projet lié à Unity Cloud ?).";
            case SessionError.RateLimitExceeded: return "Trop de tentatives : réessaie dans quelques secondes.";
            case SessionError.NetworkManagerNotInitialized:
            case SessionError.TransportComponentMissing:
                return "Réseau non installé : lancer Tools/Claudius/Network/Construire le réseau dans l'éditeur.";
            case SessionError.NetworkManagerStartFailed:
            case SessionError.NetworkSetupFailed: return "Impossible de démarrer la connexion réseau.";
            case SessionError.QoSMeasurementFailed: return "Aucun relais joignable : vérifie la connexion Internet.";
            case SessionError.AllocationNotFound: return "Le relais de cette partie n'existe plus.";
            default: return null;
        }
    }
}
