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

/// <summary>En que esta el modo "solo con cromos".</summary>
public enum CardsPhase
{
    /// <summary>No esta en modo cromos.</summary>
    None,
    /// <summary>Varios juegos juntos sumando horas hasta llegar al minimo para soltar cromos.</summary>
    Hours,
    /// <summary>Un solo juego soltando cromos (con varios a la vez Steam casi no suelta).</summary>
    Drops,
}

public enum EngineNoticeKind
{
    CardsReadFailed,
    LibraryRefreshFailed,
    NoCardsLeft,
    CardsDropped,
}

/// <summary>Aviso para mostrar al usuario. La interfaz lo traduce.</summary>
public sealed record EngineNotice(EngineNoticeKind Kind, string? Detail = null, int Count = 0);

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
public sealed class SteamLoginException(EResult result) : Exception($"Steam login failed: {result}")
{
    public EResult Result { get; } = result;

    /// <summary>La sesion guardada ya no sirve y hay que volver a loguearse.</summary>
    public bool IsTokenProblem =>
        Result is EResult.InvalidPassword or EResult.AccessDenied or EResult.Expired or EResult.Revoked;
}

public enum SteamIdleError
{
    NotLoggedIn,
    ConnectFailed,
    ConnectionLost,
    PrivacyReadFailed,
    PrivacyChangeRejected,
    /// <summary>No se pudo leer la billetera o el precio en la pagina del mercado.</summary>
    MarketReadFailed,
    /// <summary>Steam esta limitando las consultas al mercado.</summary>
    MarketRateLimited,
}

/// <summary>Error del motor con un codigo; la interfaz muestra el texto en el idioma elegido.</summary>
public sealed class SteamIdleException(SteamIdleError error, string? detail = null)
    : Exception(detail is null ? error.ToString() : $"{error}: {detail}")
{
    public SteamIdleError Error { get; } = error;
    public string? Detail { get; } = detail;
}

/// <summary>La sesion web (cookie) no fue aceptada por Steam.</summary>
public sealed class SteamWebAuthException() : Exception("Steam rejected the web session.");
