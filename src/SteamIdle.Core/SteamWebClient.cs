using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SteamIdle.Core;

/// <summary>
/// Llamadas a steamcommunity.com y a la Web API usando el access token de la sesion
/// (la cookie steamLoginSecure se arma sola, no hace falta pegarla).
/// </summary>
internal sealed partial class SteamWebClient : IDisposable
{
    const string Community = "https://steamcommunity.com";
    static readonly Uri CommunityUri = new(Community);

    readonly CookieContainer cookies = new();
    readonly HttpClient http;
    ulong steamId;
    string? accessToken;
    string? sessionId;

    public SteamWebClient()
    {
        var handler = new HttpClientHandler
        {
            CookieContainer = cookies,
            UseCookies = true,
            AutomaticDecompression = DecompressionMethods.All,
        };
        http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
    }

    public void SetSession(ulong id, string token)
    {
        steamId = id;
        accessToken = token;
        cookies.Add(new Cookie("steamLoginSecure", $"{id}%7C%7C{token}", "/", "steamcommunity.com")
        {
            Secure = true,
            HttpOnly = true,
        });
    }

    public void Clear()
    {
        steamId = 0;
        accessToken = null;
        sessionId = null;
        foreach (Cookie c in cookies.GetCookies(CommunityUri))
            c.Expired = true;
    }

    // ---------------------------------------------------------------- Juegos

    public async Task<List<GameInfo>> GetOwnedGamesAsync(CancellationToken ct)
    {
        var url = "https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/" +
                  $"?access_token={Uri.EscapeDataString(accessToken ?? "")}&steamid={steamId}" +
                  "&include_appinfo=true&include_played_free_games=true&skip_unvetted_apps=false";

        using var resp = await http.GetAsync(url, ct);
        ThrowIfUnauthorized(resp);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        var list = new List<GameInfo>();
        if (!doc.RootElement.TryGetProperty("response", out var r) || !r.TryGetProperty("games", out var games))
            return list;

        foreach (var g in games.EnumerateArray())
        {
            var appId = g.GetProperty("appid").GetUInt32();
            var name = g.TryGetProperty("name", out var n) ? n.GetString() : null;
            var minutes = g.TryGetProperty("playtime_forever", out var p) ? p.GetInt32() : 0;
            var hash = g.TryGetProperty("img_icon_url", out var i) ? i.GetString() : null;

            list.Add(new GameInfo
            {
                AppId = appId,
                Name = string.IsNullOrWhiteSpace(name) ? $"App {appId}" : name,
                MinutesPlayed = minutes,
                IconUrl = string.IsNullOrEmpty(hash)
                    ? null
                    : $"https://media.steampowered.com/steamcommunity/public/images/apps/{appId}/{hash}.jpg",
            });
        }
        return list;
    }

    // ---------------------------------------------------------------- Cromos

    [GeneratedRegex(@"/gamecards/(\d+)/")]
    private static partial Regex GameCardsRx();

    [GeneratedRegex(@"progress_info_bold""\s*>\s*(\d+)\s+card drops? remaining", RegexOptions.IgnoreCase)]
    private static partial Regex DropsRx();

    [GeneratedRegex(@"/badges/\?p=(\d+)")]
    private static partial Regex PageRx();

    /// <summary>
    /// Lee la pagina de insignias y devuelve AppID -> cromos por soltar.
    /// No hay API oficial para esto: si Steam cambia la pagina, esto es lo primero que se rompe.
    /// </summary>
    public async Task<Dictionary<uint, int>> GetCardDropsAsync(CancellationToken ct)
    {
        var result = new Dictionary<uint, int>();
        var lastPage = 1;

        for (var page = 1; page <= lastPage && page <= 200; page++)
        {
            var html = await GetCommunityHtmlAsync($"{Community}/profiles/{steamId}/badges/?l=english&p={page}", ct);

            if (page == 1)
                foreach (Match m in PageRx().Matches(html))
                    lastPage = Math.Max(lastPage, int.Parse(m.Groups[1].Value));

            var rows = html.Split("badge_row is_link");
            for (var i = 1; i < rows.Length; i++)
            {
                var app = GameCardsRx().Match(rows[i]);
                if (!app.Success)
                    continue;
                var drops = DropsRx().Match(rows[i]);
                result[uint.Parse(app.Groups[1].Value)] = drops.Success ? int.Parse(drops.Groups[1].Value) : 0;
            }
        }
        return result;
    }

    // ---------------------------------------------------------------- Privacidad

    [GeneratedRegex(@"data-profile-edit=""([^""]*)""")]
    private static partial Regex ProfileEditRx();

    public async Task<PrivacyState> GetPrivacyAsync(CancellationToken ct)
    {
        var html = await GetCommunityHtmlAsync($"{Community}/profiles/{steamId}/edit/settings?l=english", ct);
        var m = ProfileEditRx().Match(html);
        if (!m.Success)
            throw new InvalidOperationException("No se pudo leer la configuración de privacidad de Steam.");

        using var doc = JsonDocument.Parse(WebUtility.HtmlDecode(m.Groups[1].Value));
        var privacy = doc.RootElement.GetProperty("Privacy");

        var settings = new Dictionary<string, int>();
        foreach (var p in privacy.GetProperty("PrivacySettings").EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.Number)
                settings[p.Name] = p.Value.GetInt32();

        var comments = privacy.TryGetProperty("eCommentPermission", out var c) && c.ValueKind == JsonValueKind.Number
            ? c.GetInt32()
            : 1;
        return new PrivacyState(settings, comments);
    }

    /// <summary>
    /// Cambia solo "Detalles de juego" y "Horas de juego". El resto queda como estaba en <paramref name="current"/>.
    /// </summary>
    public async Task<PrivacyState> SetGameDetailsAsync(PrivacyState current, bool hide, CancellationToken ct)
    {
        var settings = new Dictionary<string, int>(current.Settings);
        var value = hide ? 1 : 3;
        settings["PrivacyOwnedGames"] = value;
        settings["PrivacyPlaytime"] = value;

        var sid = await EnsureSessionIdAsync(ct);
        var baseUrl = $"{Community}/profiles/{steamId}";

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/ajaxsetprivacy/")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["sessionid"] = sid,
                ["Privacy"] = JsonSerializer.Serialize(settings),
                ["eCommentPermission"] = current.CommentPermission.ToString(),
            }),
        };
        req.Headers.Referrer = new Uri($"{baseUrl}/edit/settings");
        req.Headers.Add("Origin", Community);

        using var resp = await http.SendAsync(req, ct);
        ThrowIfUnauthorized(resp);
        resp.EnsureSuccessStatusCode();

        var body = await resp.Content.ReadAsStringAsync(ct);
        var success = 0;
        try
        {
            using var d = JsonDocument.Parse(body);
            if (d.RootElement.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.Number)
                success = s.GetInt32();
        }
        catch (JsonException) { }

        if (success != 1)
        {
            sessionId = null; // por si el sessionid quedo viejo, el proximo intento pide otro
            throw new InvalidOperationException($"Steam rechazó el cambio de privacidad (código {success}).");
        }
        return new PrivacyState(settings, current.CommentPermission);
    }

    // ---------------------------------------------------------------- Ayudas

    async Task<string> EnsureSessionIdAsync(CancellationToken ct)
    {
        if (sessionId is not null)
            return sessionId;

        // GET inicial: Steam asigna un sessionid real a la sesion (lo que arreglo el 401 en el script).
        try { using var _ = await http.GetAsync(Community + "/", ct); }
        catch (HttpRequestException) { }

        sessionId = cookies.GetCookies(CommunityUri)["sessionid"]?.Value;
        if (string.IsNullOrEmpty(sessionId))
        {
            sessionId = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
            cookies.Add(new Cookie("sessionid", sessionId, "/", "steamcommunity.com") { Secure = true });
        }
        return sessionId;
    }

    async Task<string> GetCommunityHtmlAsync(string url, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, ct);
        ThrowIfUnauthorized(resp);
        if (resp.RequestMessage?.RequestUri?.AbsolutePath.StartsWith("/login", StringComparison.OrdinalIgnoreCase) == true)
            throw new SteamWebAuthException();
        resp.EnsureSuccessStatusCode();

        var html = await resp.Content.ReadAsStringAsync(ct);
        if (html.Contains("g_steamID = false", StringComparison.Ordinal))
            throw new SteamWebAuthException();
        return html;
    }

    static void ThrowIfUnauthorized(HttpResponseMessage resp)
    {
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new SteamWebAuthException();
    }

    public void Dispose() => http.Dispose();
}
