using SteamKit2;

namespace SteamIdle.Core;

/// <summary>Un juego de la biblioteca de la cuenta.</summary>
public sealed class GameInfo
{
    public required uint AppId { get; init; }
    public required string Name { get; init; }
    public string? IconUrl { get; init; }

    /// <summary>Tiempo total jugado, en minutos.</summary>
    public int MinutesPlayed { get; set; }

    /// <summary>Cromos que todavia puede soltar el juego (0 si no tiene o ya los solto).</summary>
    public int CardsRemaining { get; set; }
}

public enum ConnectionState
{
    Disconnected,
    Connecting,
    /// <summary>Conectado a Steam pero todavia sin iniciar sesion.</summary>
    Connected,
    Online,
    Reconnecting,
}

/// <summary>
/// Configuracion de privacidad tal como la tiene Steam. Se guarda entera para
/// que al cambiar "Detalles de juego" no se pise el resto (perfil, inventario, etc.).
/// </summary>
public sealed class PrivacyState
{
    internal PrivacyState(Dictionary<string, int> settings, int commentPermission)
    {
        Settings = settings;
        CommentPermission = commentPermission;
    }

    /// <summary>Valores 1 = privado, 2 = solo amigos, 3 = publico.</summary>
    public IReadOnlyDictionary<string, int> Settings { get; }

    public int CommentPermission { get; }

    /// <summary>True si "Detalles de juego" esta en privado (te ven En linea, no el juego).</summary>
    public bool GameDetailsHidden =>
        Settings.TryGetValue("PrivacyOwnedGames", out var v) && v == 1;
}

/// <summary>Steam rechazo el inicio de sesion con un codigo concreto.</summary>
public sealed class SteamLoginException(EResult result) : Exception(Describe(result))
{
    public EResult Result { get; } = result;

    /// <summary>La sesion guardada ya no sirve y hay que volver a loguearse.</summary>
    public bool IsTokenProblem =>
        Result is EResult.InvalidPassword or EResult.AccessDenied or EResult.Expired or EResult.Revoked;

    public static string Describe(EResult result) => result switch
    {
        EResult.InvalidPassword => "Usuario o contraseña incorrectos.",
        EResult.AccessDenied or EResult.Expired or EResult.Revoked => "La sesión guardada venció. Iniciá sesión de nuevo.",
        EResult.RateLimitExceeded or EResult.AccountLoginDeniedThrottle => "Demasiados intentos. Esperá un rato y probá de nuevo.",
        EResult.InvalidLoginAuthCode or EResult.TwoFactorCodeMismatch => "El código de Steam Guard no es correcto.",
        EResult.ServiceUnavailable or EResult.TryAnotherCM => "Steam no está disponible ahora. Probá en unos minutos.",
        _ => $"Steam rechazó el inicio de sesión ({result}).",
    };
}

/// <summary>La sesion web (cookie) no fue aceptada por Steam.</summary>
public sealed class SteamWebAuthException() : Exception("Steam no aceptó la sesión web.");
