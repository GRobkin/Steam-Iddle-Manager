using SteamKit2;
using SteamKit2.Authentication;
using SteamKit2.Internal;

namespace SteamIdle.Core;

/// <summary>
/// Conexion de cliente de Steam (como ArchiSteamFarm) usando SteamKit2.
/// Se encarga de conectar, loguear, reconectar sola y mandar el mensaje de "jugando".
/// </summary>
public sealed class SteamConnection : IDisposable
{
    // Identifica esta sesion. Si fuera igual a la del cliente de Steam de la PC, se patearian entre si.
    const uint LoginId = 0x53494D31;
    static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    readonly SteamClient client = new();
    readonly CallbackManager manager;
    readonly SteamUser user;
    readonly SteamFriends friends;
    readonly SemaphoreSlim connectLock = new(1, 1);

    volatile bool disposed;
    volatile bool isConnected;
    volatile bool isLoggedOn;
    volatile bool keepOnline;
    int reconnecting;
    int reconnectAttempt;

    TaskCompletionSource? connectTcs;
    TaskCompletionSource<SteamUser.LoggedOnCallback>? logonTcs;
    string? accountName;
    string? refreshToken;
    uint[] playing = [];

    public SteamConnection()
    {
        manager = new CallbackManager(client);
        user = client.GetHandler<SteamUser>()!;
        friends = client.GetHandler<SteamFriends>()!;

        manager.Subscribe<SteamClient.ConnectedCallback>(OnConnected);
        manager.Subscribe<SteamClient.DisconnectedCallback>(OnDisconnected);
        manager.Subscribe<SteamUser.LoggedOnCallback>(OnLoggedOn);
        manager.Subscribe<SteamUser.LoggedOffCallback>(OnLoggedOff);
        manager.Subscribe<SteamUser.AccountInfoCallback>(OnAccountInfo);
        manager.Subscribe<SteamUser.PlayingSessionStateCallback>(OnPlayingSessionState);
        manager.Subscribe<SteamFriends.PersonaStateCallback>(OnPersonaState);

        var items = new ItemAnnouncementHandler();
        items.Announced += count => ItemsAnnounced?.Invoke(count);
        client.AddHandler(items);

        new Thread(CallbackLoop) { IsBackground = true, Name = "SteamKit2 callbacks" }.Start();
    }

    public ConnectionState State { get; private set; } = ConnectionState.Disconnected;

    /// <summary>True cuando estas jugando desde otro lado (por ejemplo Steam en la PC): el idle queda en pausa.</summary>
    public bool PlayingBlocked { get; private set; }

    public ulong SteamId => client.SteamID?.ConvertToUInt64() ?? 0;

    public event Action<ConnectionState>? StateChanged;
    public event Action<string>? PersonaNameChanged;

    /// <summary>Direccion de la foto de perfil (null si usa la de por defecto).</summary>
    public event Action<string?>? AvatarChanged;
    public event Action<bool>? PlayingBlockedChanged;
    public event Action<EResult>? LoggedOff;

    /// <summary>Steam informo la cantidad de items nuevos en el inventario.</summary>
    public event Action<uint>? ItemsAnnounced;

    /// <summary>La sesion guardada dejo de servir mientras se reconectaba: hay que volver a loguearse.</summary>
    public event Action<EResult>? SessionLost;

    void CallbackLoop()
    {
        while (!disposed)
            manager.RunWaitCallbacks(TimeSpan.FromMilliseconds(500));
    }

    void SetState(ConnectionState s)
    {
        if (State == s)
            return;
        State = s;
        StateChanged?.Invoke(s);
    }

    // ---------------------------------------------------------------- Conexion

    public async Task EnsureConnectedAsync(CancellationToken ct = default)
    {
        await connectLock.WaitAsync(ct);
        try
        {
            if (isConnected)
                return;
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            connectTcs = tcs;
            if (State != ConnectionState.Reconnecting)
                SetState(ConnectionState.Connecting);
            client.Connect();
            await tcs.Task.WaitAsync(RequestTimeout, ct);
        }
        finally
        {
            connectLock.Release();
        }
    }

    void OnConnected(SteamClient.ConnectedCallback _)
    {
        isConnected = true;
        if (State != ConnectionState.Reconnecting)
            SetState(ConnectionState.Connected);
        connectTcs?.TrySetResult();
    }

    void OnDisconnected(SteamClient.DisconnectedCallback cb)
    {
        isConnected = false;
        isLoggedOn = false;
        connectTcs?.TrySetException(new SteamIdleException(SteamIdleError.ConnectFailed));
        logonTcs?.TrySetException(new SteamIdleException(SteamIdleError.ConnectionLost));

        if (keepOnline && !disposed)
        {
            SetState(ConnectionState.Reconnecting);
            if (Interlocked.CompareExchange(ref reconnecting, 1, 0) == 0)
                _ = ReconnectLoopAsync();
        }
        else
        {
            SetState(ConnectionState.Disconnected);
        }
    }

    async Task ReconnectLoopAsync()
    {
        try
        {
            while (keepOnline && !disposed)
            {
                // 5 s, 10 s, 20 s ... hasta 5 minutos entre intentos.
                var seconds = Math.Min(300, 5 * Math.Pow(2, Math.Min(reconnectAttempt, 6)));
                reconnectAttempt++;
                await Task.Delay(TimeSpan.FromSeconds(seconds));
                if (!keepOnline || disposed)
                    return;
                try
                {
                    await EnsureConnectedAsync();
                    await LogOnCoreAsync(CancellationToken.None);
                    reconnectAttempt = 0;
                    return;
                }
                catch (SteamLoginException ex) when (ex.IsTokenProblem)
                {
                    keepOnline = false;
                    client.Disconnect();
                    SetState(ConnectionState.Disconnected);
                    SessionLost?.Invoke(ex.Result);
                    return;
                }
                catch (Exception)
                {
                    // Sin red o Steam caido: se reintenta en la proxima vuelta.
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref reconnecting, 0);
        }
    }

    // ---------------------------------------------------------------- Autenticacion

    public async Task<AuthPollResult> AuthenticateWithCredentialsAsync(
        string username, string password, IAuthenticator authenticator, CancellationToken ct)
    {
        await EnsureConnectedAsync(ct);
        var session = await client.Authentication.BeginAuthSessionViaCredentialsAsync(new AuthSessionDetails
        {
            Username = username,
            Password = password,
            IsPersistentSession = true,
            Authenticator = authenticator,
            DeviceFriendlyName = "Steam Idle Manager",
        });
        return await session.PollingWaitForResultAsync(ct);
    }

    /// <param name="onChallengeUrl">Se llama con el texto del QR, y otra vez cada vez que Steam lo renueva.</param>
    public async Task<AuthPollResult> AuthenticateWithQrAsync(Action<string> onChallengeUrl, CancellationToken ct)
    {
        await EnsureConnectedAsync(ct);
        var session = await client.Authentication.BeginAuthSessionViaQRAsync(new AuthSessionDetails
        {
            IsPersistentSession = true,
            DeviceFriendlyName = "Steam Idle Manager",
        });
        session.ChallengeURLChanged = () => onChallengeUrl(session.ChallengeURL);
        onChallengeUrl(session.ChallengeURL);
        return await session.PollingWaitForResultAsync(ct);
    }

    public async Task<AccessTokenGenerateResult> GenerateAccessTokenAsync(ulong steamId, string token)
    {
        await EnsureConnectedAsync();
        return await client.Authentication.GenerateAccessTokenForAppAsync(new SteamID(steamId), token, true);
    }

    // ---------------------------------------------------------------- Login / logout

    /// <summary>Entra con el refresh token (sin contrasena). Despues se mantiene conectado solo.</summary>
    public async Task LogOnAsync(string account, string token, CancellationToken ct)
    {
        accountName = account;
        refreshToken = token;
        await EnsureConnectedAsync(ct);
        await LogOnCoreAsync(ct);
        keepOnline = true;
    }

    async Task LogOnCoreAsync(CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<SteamUser.LoggedOnCallback>(TaskCreationOptions.RunContinuationsAsynchronously);
        logonTcs = tcs;
        user.LogOn(new SteamUser.LogOnDetails
        {
            Username = accountName,
            AccessToken = refreshToken,
            ShouldRememberPassword = true,
            LoginID = LoginId,
        });

        var cb = await tcs.Task.WaitAsync(RequestTimeout, ct);
        if (cb.Result != EResult.OK)
            throw new SteamLoginException(cb.Result);

        isLoggedOn = true;
        friends.SetPersonaState(EPersonaState.Online);
        // Pide los datos del propio perfil (nombre y foto); llegan en PersonaStateCallback.
        friends.RequestFriendInfo(client.SteamID!, EClientPersonaStateFlag.PlayerName | EClientPersonaStateFlag.Presence);
        SendGamesPlayed();
        SetState(ConnectionState.Online);
    }

    public void LogOff()
    {
        keepOnline = false;
        playing = [];
        PlayingBlocked = false;
        if (isLoggedOn)
            user.LogOff();
        client.Disconnect();
    }

    void OnLoggedOn(SteamUser.LoggedOnCallback cb) => logonTcs?.TrySetResult(cb);

    void OnLoggedOff(SteamUser.LoggedOffCallback cb)
    {
        isLoggedOn = false;
        LoggedOff?.Invoke(cb.Result);
        if (keepOnline)
            client.Disconnect(); // dispara la reconexion
    }

    void OnAccountInfo(SteamUser.AccountInfoCallback cb) => PersonaNameChanged?.Invoke(cb.PersonaName);

    void OnPersonaState(SteamFriends.PersonaStateCallback cb)
    {
        if (client.SteamID is null || cb.FriendID != client.SteamID)
            return; // solo interesa el propio perfil

        var hash = cb.AvatarHash;
        var url = hash is { Length: > 0 } && hash.Any(b => b != 0)
            ? $"https://avatars.steamstatic.com/{Convert.ToHexString(hash).ToLowerInvariant()}_medium.jpg"
            : null;
        AvatarChanged?.Invoke(url);
    }

    // ---------------------------------------------------------------- Idle

    /// <summary>Le dice a Steam que estas "jugando" a estos juegos (lista vacia = nada).</summary>
    public void SetGamesPlayed(IReadOnlyCollection<uint> appIds)
    {
        playing = appIds.ToArray();
        SendGamesPlayed();
    }

    void SendGamesPlayed()
    {
        if (!isLoggedOn)
            return;
        // Si estas jugando en otro lado, no se manda nada: si no, Steam cortaria tu juego de verdad.
        if (PlayingBlocked && playing.Length > 0)
            return;

        var msg = new ClientMsgProtobuf<CMsgClientGamesPlayed>(EMsg.ClientGamesPlayedWithDataBlob);
        foreach (var id in playing)
            msg.Body.games_played.Add(new CMsgClientGamesPlayed.GamePlayed { game_id = id });
        client.Send(msg);
    }

    void OnPlayingSessionState(SteamUser.PlayingSessionStateCallback cb)
    {
        if (PlayingBlocked == cb.PlayingBlocked)
            return;
        PlayingBlocked = cb.PlayingBlocked;
        PlayingBlockedChanged?.Invoke(PlayingBlocked);
        if (!PlayingBlocked)
            SendGamesPlayed(); // volviste a quedar libre: se retoma el idle
    }

    public void Dispose()
    {
        if (disposed)
            return;
        keepOnline = false;
        try
        {
            if (isLoggedOn)
                user.LogOff();
            client.Disconnect();
        }
        catch (Exception) { }
        disposed = true;
    }
}
