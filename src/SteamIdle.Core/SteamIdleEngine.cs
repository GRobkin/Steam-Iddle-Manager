using System.Text.Json;
using SteamKit2.Authentication;

namespace SteamIdle.Core;

/// <summary>
/// Motor de Steam Idle Manager: login, biblioteca, cromos, idle y privacidad.
/// No sabe nada de ventanas: la interfaz (o un modo consola) se cuelga de los eventos.
/// Los eventos pueden llegar desde cualquier hilo.
/// </summary>
public sealed class SteamIdleEngine : IDisposable
{
    /// <summary>Steam acepta hasta 32 juegos "en marcha" a la vez.</summary>
    public const int MaxGames = 32;

    /// <summary>
    /// Horas minimas antes de que muchas cuentas empiecen a recibir cromos de un juego
    /// (mismo valor por defecto que ArchiSteamFarm).
    /// </summary>
    public const int HoursUntilCardDrops = 3;

    static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(10);
    static readonly TimeSpan ItemRefreshDelay = TimeSpan.FromSeconds(20);

    readonly SteamConnection conn = new();
    readonly SteamWebClient web = new();
    readonly SessionStore store;
    readonly SemaphoreSlim tokenLock = new(1, 1);
    readonly SemaphoreSlim refreshLock = new(1, 1);
    readonly object gate = new();
    readonly Timer refreshTimer;
    readonly Timer itemTimer;

    string? refreshToken;
    string? accessToken;
    DateTimeOffset accessTokenExpires;
    bool rememberSession;
    uint lastItemCount;
    List<GameInfo> games = [];
    uint[] running = [];

    public SteamIdleEngine(string dataDirectory)
    {
        store = new SessionStore(Path.Combine(dataDirectory, "sesion.dat"));
        refreshTimer = new Timer(_ => _ = BackgroundRefreshAsync());
        itemTimer = new Timer(_ => _ = BackgroundRefreshAsync());

        conn.StateChanged += s => StateChanged?.Invoke(s);
        conn.PlayingBlockedChanged += b => PlayingBlockedChanged?.Invoke(b);
        conn.PersonaNameChanged += name =>
        {
            PersonaName = name;
            AccountChanged?.Invoke();
        };
        conn.AvatarChanged += url =>
        {
            if (AvatarUrl == url)
                return;
            AvatarUrl = url;
            AccountChanged?.Invoke();
        };
        conn.SessionLost += _ =>
        {
            store.Delete();
            ResetAccount();
            SessionExpired?.Invoke();
        };
        conn.ItemsAnnounced += OnItemsAnnounced;
    }

    // ---------------------------------------------------------------- Estado

    public ConnectionState State => conn.State;
    public bool PlayingBlocked => conn.PlayingBlocked;
    public bool IsLoggedIn => SteamId != 0;
    public string? AccountName { get; private set; }
    public string? PersonaName { get; private set; }

    /// <summary>Foto de perfil de Steam (tamano mediano, 64x64). Null si no hay o todavia no llego.</summary>
    public string? AvatarUrl { get; private set; }

    public ulong SteamId { get; private set; }

    /// <summary>Si se inicio con "solo con cromos", en que fase esta.</summary>
    public CardsPhase CardsPhase { get; private set; }

    public bool CardsMode => CardsPhase != CardsPhase.None;

    public IReadOnlyList<GameInfo> Games
    {
        get { lock (gate) return games.ToList(); }
    }

    public IReadOnlyCollection<uint> Running
    {
        get { lock (gate) return running; }
    }

    public event Action<ConnectionState>? StateChanged;
    public event Action? AccountChanged;
    public event Action? GamesChanged;
    public event Action? RunningChanged;
    public event Action<bool>? PlayingBlockedChanged;
    public event Action? SessionExpired;

    /// <summary>Avisos para mostrar al usuario (errores no fatales, cromos que cayeron, etc.).</summary>
    public event Action<EngineNotice>? Notice;

    /// <summary>Si es true, la sesion queda guardada en sesion.dat para no volver a loguearse.</summary>
    public bool RememberSession
    {
        get => rememberSession;
        set
        {
            rememberSession = value;
            if (value)
                SaveSession();
            else
                store.Delete();
        }
    }

    // ---------------------------------------------------------------- Login

    /// <summary>Entra con la sesion guardada, si hay. Devuelve false si no hay o vencio.</summary>
    public async Task<bool> TryResumeSessionAsync(CancellationToken ct = default)
    {
        var saved = store.Load();
        if (saved is null)
            return false;
        try
        {
            rememberSession = true;
            await CompleteLoginAsync(saved.AccountName, saved.RefreshToken, null, ct);
            return true;
        }
        catch (SteamLoginException ex) when (ex.IsTokenProblem)
        {
            store.Delete();
            return false;
        }
    }

    public async Task LoginWithCredentialsAsync(
        string username, string password, IAuthenticator authenticator, CancellationToken ct = default)
    {
        var result = await conn.AuthenticateWithCredentialsAsync(username, password, authenticator, ct);
        await CompleteLoginAsync(result.AccountName, result.RefreshToken, result.AccessToken, ct);
    }

    public async Task LoginWithQrAsync(Action<string> onChallengeUrl, CancellationToken ct = default)
    {
        var result = await conn.AuthenticateWithQrAsync(onChallengeUrl, ct);
        await CompleteLoginAsync(result.AccountName, result.RefreshToken, result.AccessToken, ct);
    }

    async Task CompleteLoginAsync(string account, string token, string? access, CancellationToken ct)
    {
        await conn.LogOnAsync(account, token, ct);
        AccountName = account;
        PersonaName ??= account;
        SteamId = conn.SteamId;
        refreshToken = token;
        if (rememberSession)
            SaveSession();
        if (!string.IsNullOrEmpty(access))
            SetAccessToken(access);
        AccountChanged?.Invoke();
    }

    /// <summary>Cierra la sesion y borra la sesion guardada.</summary>
    public void Logout()
    {
        store.Delete();
        conn.LogOff();
        ResetAccount();
    }

    void ResetAccount()
    {
        lock (gate)
        {
            games = [];
            running = [];
        }
        CardsPhase = CardsPhase.None;
        refreshTimer.Change(Timeout.Infinite, Timeout.Infinite);
        itemTimer.Change(Timeout.Infinite, Timeout.Infinite);
        lastItemCount = 0;
        AccountName = null;
        PersonaName = null;
        AvatarUrl = null;
        SteamId = 0;
        refreshToken = null;
        accessToken = null;
        web.Clear();
        AccountChanged?.Invoke();
        GamesChanged?.Invoke();
        RunningChanged?.Invoke();
    }

    void SaveSession()
    {
        if (AccountName is not null && refreshToken is not null && SteamId != 0)
            store.Save(new SavedSession(AccountName, SteamId, refreshToken));
    }

    // ---------------------------------------------------------------- Biblioteca y cromos

    /// <summary>Vuelve a leer juegos, horas y cromos.</summary>
    public async Task RefreshLibraryAsync(CancellationToken ct = default)
    {
        await refreshLock.WaitAsync(ct);
        try
        {
            var owned = await WebAsync(web.GetOwnedGamesAsync, ct);

            Dictionary<uint, int>? drops = null;
            try
            {
                drops = await WebAsync(web.GetCardDropsAsync, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Notice?.Invoke(new EngineNotice(EngineNoticeKind.CardsReadFailed, ex.Message));
            }

            var dropped = 0;
            lock (gate)
            {
                var previous = games.ToDictionary(g => g.AppId, g => g.CardsRemaining);
                foreach (var g in owned)
                {
                    var had = previous.TryGetValue(g.AppId, out var p) ? p : (int?)null;
                    g.CardsRemaining = drops is not null ? drops.GetValueOrDefault(g.AppId) : had ?? 0;
                    if (had is { } before && g.CardsRemaining < before)
                        dropped += before - g.CardsRemaining;
                }
                games = owned.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            GamesChanged?.Invoke();

            if (dropped > 0)
                Notice?.Invoke(new EngineNotice(EngineNoticeKind.CardsDropped, Count: dropped));
            if (CardsMode && drops is not null)
                UpdateCardGames();
        }
        finally
        {
            refreshLock.Release();
        }
    }

    /// <summary>Juegos con cromos por soltar, primero los que tienen mas.</summary>
    public IReadOnlyList<uint> GamesWithCards()
    {
        lock (gate)
            return games.Where(g => g.CardsRemaining > 0)
                        .OrderByDescending(g => g.CardsRemaining)
                        .Select(g => g.AppId)
                        .ToList();
    }

    void OnItemsAnnounced(uint count)
    {
        // Llego algo nuevo al inventario (por ejemplo un cromo): se actualiza en unos segundos,
        // asi si caen varios juntos se lee una sola vez.
        if (count > lastItemCount && IsLoggedIn)
            itemTimer.Change(ItemRefreshDelay, Timeout.InfiniteTimeSpan);
        lastItemCount = count;
    }

    async Task BackgroundRefreshAsync()
    {
        if (!IsLoggedIn || conn.State != ConnectionState.Online)
            return;
        try
        {
            await RefreshLibraryAsync();
        }
        catch (Exception ex)
        {
            Notice?.Invoke(new EngineNotice(EngineNoticeKind.LibraryRefreshFailed, ex.Message));
        }
    }

    // ---------------------------------------------------------------- Idle

    /// <summary>
    /// Pone "en marcha" estos juegos (reemplaza los anteriores). Devuelve cuantos arrancaron:
    /// si se pasan mas de <see cref="MaxGames"/>, se usan los primeros.
    /// Sirve para sumar horas: con varios juegos a la vez Steam casi no suelta cromos.
    /// </summary>
    public int StartIdle(IEnumerable<uint> appIds) => StartIdleCore(appIds, CardsPhase.None);

    /// <summary>
    /// Modo cromos, igual que ArchiSteamFarm:
    /// los juegos con <see cref="HoursUntilCardDrops"/> horas o mas se corren de a uno hasta que
    /// sueltan todo; los que tienen menos se corren juntos (hasta 32) solo para juntar horas.
    /// Se revisa cada 10 minutos y cada vez que cae un item. Cuando no quedan cromos, para.
    /// Devuelve cuantos juegos arrancaron (0 si no hay cromos por soltar).
    /// </summary>
    public int StartCardIdle()
    {
        var (ids, phase) = NextCardBatch();
        return StartIdleCore(ids, phase);
    }

    public void StopIdle() => StartIdleCore([], CardsPhase.None);

    int StartIdleCore(IEnumerable<uint> appIds, CardsPhase phase)
    {
        uint[] ids;
        lock (gate)
        {
            ids = appIds.Distinct().Take(MaxGames).ToArray();
            running = ids;
        }
        CardsPhase = ids.Length > 0 ? phase : CardsPhase.None;
        conn.SetGamesPlayed(ids);

        if (ids.Length > 0)
            refreshTimer.Change(RefreshInterval, RefreshInterval);
        else
            refreshTimer.Change(Timeout.Infinite, Timeout.Infinite);

        RunningChanged?.Invoke();
        return ids.Length;
    }

    (uint[] Ids, CardsPhase Phase) NextCardBatch()
    {
        const int threshold = HoursUntilCardDrops * 60;
        lock (gate)
        {
            var withCards = games.Where(g => g.CardsRemaining > 0).ToList();

            var ready = withCards.Where(g => g.MinutesPlayed >= threshold).ToList();
            if (ready.Count > 0)
            {
                // Si el que ya estaba soltando cromos sigue teniendo, no se cambia.
                if (running.Length == 1 && ready.Any(g => g.AppId == running[0]))
                    return ([running[0]], CardsPhase.Drops);
                var next = ready.OrderByDescending(g => g.CardsRemaining)
                                .ThenByDescending(g => g.MinutesPlayed)
                                .First();
                return ([next.AppId], CardsPhase.Drops);
            }

            // Ninguno llego al minimo: se juntan horas en todos a la vez, primero los mas cerca.
            var hours = withCards.OrderByDescending(g => g.MinutesPlayed)
                                 .Take(MaxGames)
                                 .Select(g => g.AppId)
                                 .ToArray();
            return (hours, CardsPhase.Hours);
        }
    }

    void UpdateCardGames()
    {
        var (next, phase) = NextCardBatch();
        if (next.Length == 0)
        {
            StopIdle();
            Notice?.Invoke(new EngineNotice(EngineNoticeKind.NoCardsLeft));
            return;
        }
        if (phase != CardsPhase || !next.Order().SequenceEqual(Running.Order()))
            StartIdleCore(next, phase);
    }

    // ---------------------------------------------------------------- Privacidad

    public Task<PrivacyState> GetPrivacyAsync(CancellationToken ct = default) =>
        WebAsync(web.GetPrivacyAsync, ct);

    /// <summary>
    /// Oculta (true) o muestra (false) a que jugas. Lee la configuracion actual antes,
    /// asi no se pisa el resto de la privacidad del perfil.
    /// </summary>
    public async Task<PrivacyState> SetGameDetailsHiddenAsync(bool hide, CancellationToken ct = default)
    {
        var current = await GetPrivacyAsync(ct);
        return await WebAsync(c => web.SetGameDetailsAsync(current, hide, c), ct);
    }

    // ---------------------------------------------------------------- Sesion web

    async Task<T> WebAsync<T>(Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        await GetAccessTokenAsync(force: false, ct);
        try
        {
            return await call(ct);
        }
        catch (SteamWebAuthException)
        {
            // El token web vencio o Steam no lo acepto: se pide uno nuevo y se reintenta una vez.
            await GetAccessTokenAsync(force: true, ct);
            return await call(ct);
        }
    }

    async Task GetAccessTokenAsync(bool force, CancellationToken ct)
    {
        await tokenLock.WaitAsync(ct);
        try
        {
            if (!force && accessToken is not null && DateTimeOffset.UtcNow < accessTokenExpires - TimeSpan.FromMinutes(5))
                return;
            if (refreshToken is null || SteamId == 0)
                throw new SteamIdleException(SteamIdleError.NotLoggedIn);

            var result = await conn.GenerateAccessTokenAsync(SteamId, refreshToken);
            if (!string.IsNullOrEmpty(result.RefreshToken) && result.RefreshToken != refreshToken)
            {
                refreshToken = result.RefreshToken;
                if (rememberSession)
                    SaveSession();
            }
            SetAccessToken(result.AccessToken);
        }
        finally
        {
            tokenLock.Release();
        }
    }

    void SetAccessToken(string token)
    {
        accessToken = token;
        accessTokenExpires = ReadJwtExpiry(token) ?? DateTimeOffset.UtcNow.AddHours(1);
        web.SetSession(SteamId, token);
    }

    static DateTimeOffset? ReadJwtExpiry(string jwt)
    {
        var parts = jwt.Split('.');
        if (parts.Length < 2)
            return null;
        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
            return doc.RootElement.TryGetProperty("exp", out var exp)
                ? DateTimeOffset.FromUnixTimeSeconds(exp.GetInt64())
                : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        refreshTimer.Dispose();
        itemTimer.Dispose();
        conn.Dispose();
        web.Dispose();
    }
}
