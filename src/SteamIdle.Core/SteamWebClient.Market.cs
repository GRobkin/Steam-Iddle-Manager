using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SteamIdle.Core;

/// <summary>
/// Mercado de la comunidad: billetera, inventario, precios y venta.
/// Los precios salen de las paginas del mercado (no hay API oficial): es la parte mas fragil.
/// </summary>
internal sealed partial class SteamWebClient
{
    /// <summary>Steam limita mucho las consultas al mercado: se espera entre una y otra.</summary>
    static readonly TimeSpan PriceGap = TimeSpan.FromSeconds(4);
    static readonly TimeSpan SellGap = TimeSpan.FromSeconds(1.5);

    /// <summary>Una accion (venta, gemas, pagina completa) a la vez, con pausa entre una y otra.</summary>
    readonly SemaphoreSlim marketLock = new(1, 1);

    /// <summary>Consultas livianas en paralelo (hasta 4).</summary>
    readonly SemaphoreSlim quickLock = new(4, 4);
    DateTime lastMarketCall = DateTime.MinValue;

    // ---------------------------------------------------------------- Billetera

    [GeneratedRegex(@"g_rgWalletInfo\s*=\s*(\{.*?\});", RegexOptions.Singleline)]
    private static partial Regex WalletRx();

    public async Task<WalletInfo> GetWalletAsync(CancellationToken ct)
    {
        var html = await GetCommunityHtmlAsync($"{Community}/profiles/{steamId}/inventory/?l=english", ct);
        var m = WalletRx().Match(html);
        if (!m.Success)
            throw new SteamIdleException(SteamIdleError.MarketReadFailed, "wallet");

        using var doc = JsonDocument.Parse(m.Groups[1].Value);
        var r = doc.RootElement;
        return new WalletInfo(
            Currency: (int)ReadNumber(r, "wallet_currency", 0),
            Country: r.TryGetProperty("wallet_country", out var c) ? c.GetString() : null,
            Increment: (long)ReadNumber(r, "wallet_currency_increment", 1),
            MarketMinimum: (long)ReadNumber(r, "wallet_market_minimum", 1),
            SteamFeeRate: ReadNumber(r, "wallet_fee_percent", 0.05),
            PublisherFeeRate: ReadNumber(r, "wallet_publisher_fee_percent_default", 0.10));
    }

    /// <summary>Steam a veces manda los numeros como texto ("100") y a veces como numero.</summary>
    static double ReadNumber(JsonElement obj, string name, double fallback)
    {
        if (!obj.TryGetProperty(name, out var v))
            return fallback;
        return v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble(),
            JsonValueKind.String when double.TryParse(v.GetString(), System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var d) => d,
            _ => fallback,
        };
    }

    // ---------------------------------------------------------------- Inventario

    /// <summary>
    /// Objetos vendibles de un inventario, agrupados por nombre de mercado.
    /// Cromos (753/6) y skins grises de CS2 (730/2); el resto se ignora.
    /// </summary>
    public async Task<List<MarketItem>> GetInventoryAsync(uint appId, string contextId, CancellationToken ct)
    {
        var items = new Dictionary<string, MarketItem>();
        string? start = null;

        for (var page = 0; page < 50; page++)
        {
            var url = $"{Community}/inventory/{steamId}/{appId}/{contextId}?l=english&count=2000"
                      + (start is null ? "" : $"&start_assetid={start}");
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Referrer = new Uri($"{Community}/profiles/{steamId}/inventory/");
            using var resp = await http.SendAsync(req, ct);
            ThrowIfUnauthorized(resp);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                throw new SteamIdleException(SteamIdleError.MarketRateLimited);
            resp.EnsureSuccessStatusCode();

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                break;

            var descs = new Dictionary<string, JsonElement>();
            if (root.TryGetProperty("descriptions", out var ds))
                foreach (var d in ds.EnumerateArray())
                    descs[$"{Str(d, "classid")}_{Str(d, "instanceid")}"] = d;

            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var a in assets.EnumerateArray())
                {
                    if (!descs.TryGetValue($"{Str(a, "classid")}_{Str(a, "instanceid")}", out var d))
                        continue;
                    if (Classify(appId, d) is not { } kind)
                        continue;
                    var marketable = IsTrue(d, "marketable");
                    var gems = GemAction(d);
                    // Lo que no se vende solo sirve si se puede convertir en gemas (cromos).
                    if (!marketable && gems is null)
                        continue;
                    var hash = Str(d, "market_hash_name");
                    if (string.IsNullOrEmpty(hash) || !ulong.TryParse(Str(a, "assetid"), out var assetId))
                        continue;

                    var key = marketable ? hash : hash + "|locked";
                    if (!items.TryGetValue(key, out var item))
                    {
                        var icon = Str(d, "icon_url");
                        item = new MarketItem
                        {
                            AppId = appId,
                            ContextId = contextId,
                            MarketHashName = hash,
                            Name = Str(d, "name") is { Length: > 0 } n ? n : hash,
                            TypeText = Str(d, "type"),
                            IconUrl = string.IsNullOrEmpty(icon)
                                ? null
                                : $"https://community.fastly.steamstatic.com/economy/image/{icon}/96fx96f",
                            Kind = kind,
                            Marketable = marketable,
                            GemAppId = gems?.AppId ?? 0,
                            GemItemType = gems?.ItemType ?? 0,
                            GemBorder = gems?.Border ?? 0,
                        };
                        items[key] = item;
                    }
                    item.AssetIds.Add(assetId);
                }
            }

            if (!IsTrue(root, "more_items") || Str(root, "last_assetid") is not { Length: > 0 } last)
                break;
            start = last;
        }
        return items.Values.ToList();
    }

    static MarketItemKind? Classify(uint appId, JsonElement d)
    {
        if (!d.TryGetProperty("tags", out var tags))
            return null;
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in tags.EnumerateArray())
            set.Add($"{Str(t, "category")}:{Str(t, "internal_name")}");

        return appId switch
        {
            753 when set.Contains("item_class:item_class_2") =>
                set.Contains("cardborder:cardborder_1") ? MarketItemKind.FoilCard : MarketItemKind.Card,
            // Grado consumidor (gris). Deja afuera kits de musica, cajas, stickers, etc.
            730 when set.Contains("Rarity:Rarity_Common_Weapon") => MarketItemKind.CsSkin,
            _ => null,
        };
    }

    // Accion del inventario: javascript:GetGooValue( '%contextid%', '%assetid%', 1092140, 2, 0 )
    //                                                                appid juego, tipo, borde
    [GeneratedRegex(@"GetGooValue\([^,]*,[^,]*,\s*'?(\d+)'?\s*,\s*'?(\d+)'?\s*,\s*'?(\d+)'?")]
    private static partial Regex GooActionRx();

    static (uint AppId, int ItemType, int Border)? GemAction(JsonElement d)
    {
        if (!d.TryGetProperty("owner_actions", out var actions) || actions.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var act in actions.EnumerateArray())
        {
            var m = GooActionRx().Match(Str(act, "link") ?? "");
            if (m.Success && uint.TryParse(m.Groups[1].Value, out var app) && app != 0)
                return (app, int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
        }
        return null;
    }

    static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()
            : null;

    static bool IsTrue(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var v) && v.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number => v.GetInt32() != 0,
            JsonValueKind.String => v.GetString() is "1" or "true",
            _ => false,
        };

    // ---------------------------------------------------------------- Precios

    // En la pagina del objeto el libro de ordenes viene como JSON escapado: \"amtMaxBuyOrder\":300
    [GeneratedRegex(@"amtMaxBuyOrder\\*""\s*:\s*(\d+|null)")]
    private static partial Regex MaxBuyRx();

    [GeneratedRegex(@"eCurrency\\*""\s*:\s*(\d+)")]
    private static partial Regex CurrencyRx();

    /// <summary>
    /// Mejor oferta de compra (lo que paga el comprador), en la moneda de la billetera.
    /// Null si no hay ofertas. Usa la consulta liviana de la pagina nueva del mercado
    /// (responde rapido y Steam casi no la limita); si falla, lee la pagina completa del objeto.
    /// </summary>
    public async Task<(long? MaxBuy, int Currency)> GetMaxBuyOrderAsync(uint appId, string hashName, CancellationToken ct)
    {
        try
        {
            return await GetOrderBookAsync(appId, hashName, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not SteamWebAuthException
                                   and not SteamIdleException { Error: SteamIdleError.MarketRateLimited })
        {
            return await GetMaxBuyOrderFromPageAsync(appId, hashName, ct);
        }
    }

    /// <summary>
    /// GET /market/orderbook?q=Load&amp;qp=[appid,"nombre"] con el encabezado de "query action"
    /// que usa la propia pagina. Devuelve {"data":{"success":true,"data":{"amtMaxBuyOrder":300,"eCurrency":41,...}}}.
    /// </summary>
    async Task<(long? MaxBuy, int Currency)> GetOrderBookAsync(uint appId, string hashName, CancellationToken ct)
    {
        var qp = JsonSerializer.Serialize(new object[] { appId, hashName });
        var url = $"{Community}/market/orderbook?q=Load&qp={Uri.EscapeDataString(qp)}";
        var body = await QuickGetAsync(url, req =>
        {
            req.Headers.Add("x-valve-action-type", "queryAction");
            req.Headers.Referrer = new Uri($"{Community}/market/listings/{appId}/{Uri.EscapeDataString(hashName)}");
        }, ct);

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("data", out var outer)
            || !IsTrue(outer, "success")
            || !outer.TryGetProperty("data", out var book)
            || book.ValueKind != JsonValueKind.Object)
            throw new SteamIdleException(SteamIdleError.MarketReadFailed, "orderbook");

        var currency = (int)ReadNumber(book, "eCurrency", 0);
        var max = (long)ReadNumber(book, "amtMaxBuyOrder", 0);
        return (max > 0 ? max : null, currency);
    }

    async Task<(long? MaxBuy, int Currency)> GetMaxBuyOrderFromPageAsync(uint appId, string hashName, CancellationToken ct)
    {
        var html = await MarketGetAsync(
            $"{Community}/market/listings/{appId}/{Uri.EscapeDataString(hashName)}?l=english", PriceGap, ct);
        var m = MaxBuyRx().Match(html);
        if (!m.Success)
            throw new SteamIdleException(SteamIdleError.MarketReadFailed, "orderbook");

        var c = CurrencyRx().Match(html, m.Index);
        var currency = c.Success ? int.Parse(c.Groups[1].Value) : 0;
        long? maxBuy = long.TryParse(m.Groups[1].Value, out var v) && v > 0 ? v : null;
        return (maxBuy, currency);
    }

    // ---------------------------------------------------------------- Mis publicaciones

    const int ListingsPage = 50;

    /// <summary>
    /// Todas tus publicaciones activas (incluidas las que esperan confirmacion).
    /// Usa la accion de la pagina nueva del mercado:
    /// GET /market/actions?q=QueryMyListings&amp;qp=[inicio,cantidad,{"category":"active","bGetAllData":true}]
    /// → {"data":{"eResult":1,"cTotal":40,"...":[{"listing":{"listingid":"…","original_price_per_unit":"200",
    /// "steam_fee_per_unit":"100","publisher_fee_per_unit":"100",...},"description":{...}}]}}
    /// </summary>
    public async Task<List<MyListing>> GetMyListingsAsync(CancellationToken ct)
    {
        var result = new List<MyListing>();
        var seen = new HashSet<string>();
        for (var start = 0; start < 5000; start += ListingsPage)
        {
            var qp = $"[{start},{ListingsPage},{{\"category\":\"active\",\"bGetAllData\":true}}]";
            var body = await QuickGetAsync($"{Community}/market/actions?q=QueryMyListings&qp={Uri.EscapeDataString(qp)}&l=english",
                req =>
                {
                    req.Headers.Add("x-valve-action-type", "queryAction");
                    req.Headers.Referrer = new Uri($"{Community}/market/activelistings");
                }, ct);

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
                || (int)ReadNumber(data, "eResult", 1) != 1)
                throw new SteamIdleException(SteamIdleError.MarketReadFailed, "mylistings");

            var found = 0;
            foreach (var entry in FindListingEntries(data))
            {
                found++;
                // Puede venir como {listing, description} o como la publicacion sola.
                var l = entry.TryGetProperty("listing", out var inner) && inner.ValueKind == JsonValueKind.Object
                    ? inner
                    : entry;
                var id = Str(l, "listingid") ?? Str(l, "listing_id");
                if (string.IsNullOrEmpty(id) || !seen.Add(id))
                    continue;
                if (!entry.TryGetProperty("description", out var d) && l.TryGetProperty("asset", out var asset))
                    d = asset;
                var price = (long)ReadNumber(l, "original_price_per_unit", 0)
                            + (long)ReadNumber(l, "steam_fee_per_unit", 0)
                            + (long)ReadNumber(l, "publisher_fee_per_unit", 0);
                var name = d.ValueKind == JsonValueKind.Object
                    ? Str(d, "name") ?? Str(d, "market_hash_name") ?? id
                    : id;
                result.Add(new MyListing(id, name, price));
            }

            var total = (int)ReadNumber(data, "cTotal", 0);
            if (found == 0 || start + ListingsPage >= total)
                break;
        }
        return result;
    }

    /// <summary>
    /// Las publicaciones de la respuesta, esten en el arreglo que esten: elementos {listing, description}
    /// o publicaciones sueltas (con "listingid").
    /// </summary>
    static IEnumerable<JsonElement> FindListingEntries(JsonElement data)
    {
        foreach (var p in data.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var e in p.Value.EnumerateArray())
                if (e.ValueKind == JsonValueKind.Object
                    && (e.TryGetProperty("listing", out var l) && l.ValueKind == JsonValueKind.Object
                        || e.TryGetProperty("listingid", out _) || e.TryGetProperty("listing_id", out _)))
                    yield return e;
        }
    }

    /// <summary>
    /// Retira una publicacion (POST /market/actions {"m":"CancelSellListing","mp":["id"]}, como el boton
    /// de la pagina). Steam contesta {"data":1} si salio bien; el objeto vuelve al inventario.
    /// </summary>
    /// <returns>Null si salio bien; si no, lo que contesto Steam (para mostrarlo).</returns>
    public async Task<string?> RemoveListingAsync(string listingId, CancellationToken ct)
    {
        var sid = await EnsureSessionIdAsync(ct);
        await WaitTurnAsync(SellGap, ct);
        try
        {
            // 1) Accion de la pagina nueva.
            var json = JsonSerializer.Serialize(new { m = "CancelSellListing", mp = new object[] { listingId } });
            string first;
            using (var req = new HttpRequestMessage(HttpMethod.Post, $"{Community}/market/actions")
                   {
                       Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
                   })
            {
                req.Headers.Add("x-valve-action-type", "mutationAction");
                req.Headers.Referrer = new Uri($"{Community}/market/activelistings");
                req.Headers.Add("Origin", Community);
                using var resp = await http.SendAsync(req, ct);
                ThrowIfUnauthorized(resp);
                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                    throw new SteamIdleException(SteamIdleError.MarketRateLimited);
                var body = await resp.Content.ReadAsStringAsync(ct);
                if (resp.IsSuccessStatusCode && IsOkActionResult(body))
                    return null;
                first = Describe(resp, body);
            }

            // 2) Forma vieja: POST /market/removelisting/{id} con sessionid.
            using (var req = new HttpRequestMessage(HttpMethod.Post, $"{Community}/market/removelisting/{listingId}")
                   {
                       Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["sessionid"] = sid }),
                   })
            {
                req.Headers.Referrer = new Uri($"{Community}/market/");
                req.Headers.Add("Origin", Community);
                req.Headers.Add("X-Requested-With", "XMLHttpRequest");
                using var resp = await http.SendAsync(req, ct);
                ThrowIfUnauthorized(resp);
                if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                    throw new SteamIdleException(SteamIdleError.MarketRateLimited);
                var body = await resp.Content.ReadAsStringAsync(ct);
                // Contesta [] (o un JSON chico) cuando sale bien.
                var trimmed = body.TrimStart();
                if (resp.IsSuccessStatusCode
                    && (trimmed.StartsWith('[') || trimmed.StartsWith('{') && body.Contains("\"success\":true")))
                    return null;
                if (!resp.IsSuccessStatusCode)
                    sessionId = null;
                return $"{first} / {Describe(resp, body)}";
            }
        }
        finally
        {
            lastMarketCall = DateTime.UtcNow;
            marketLock.Release();
        }
    }

    /// <summary>La accion nueva devuelve {"data":1} si salio bien.</summary>
    static bool IsOkActionResult(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                   && doc.RootElement.TryGetProperty("data", out var d)
                   && (d.ValueKind == JsonValueKind.True
                       || d.ValueKind == JsonValueKind.Number && d.TryGetInt32(out var r) && r == 1);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>"HTTP 403: {...}" recortado, para mostrar que contesto Steam.</summary>
    static string Describe(HttpResponseMessage resp, string body)
    {
        var text = body.Trim().ReplaceLineEndings(" ");
        if (text.StartsWith('<'))
            text = "html";
        if (text.Length > 80)
            text = text[..80] + "…";
        return $"HTTP {(int)resp.StatusCode}{(text.Length > 0 ? ": " + text : "")}";
    }

    // ---------------------------------------------------------------- Gemas

    /// <summary>Gemas que da una unidad de este tipo de cromo (consulta del propio inventario de Steam).</summary>
    public async Task<int?> GetGemValueAsync(uint gemAppId, int itemType, int border, CancellationToken ct)
    {
        var body = await QuickGetAsync(
            $"{Community}/auction/ajaxgetgoovalueforitemtype/?appid={gemAppId}&item_type={itemType}&border_color={border}",
            req => req.Headers.Referrer = new Uri($"{Community}/profiles/{steamId}/inventory/"), ct);
        using var doc = JsonDocument.Parse(body);
        var v = (int)ReadNumber(doc.RootElement, "goo_value", 0);
        return v > 0 ? v : null;
    }

    /// <summary>
    /// Convierte una unidad en gemas (POST ajaxgrindintogoo, como el boton del inventario).
    /// <paramref name="expectedGems"/> tiene que coincidir con lo que Steam calcula, si no la rechaza.
    /// </summary>
    public async Task<SellResult> GrindIntoGemsAsync(uint gemAppId, string contextId, ulong assetId, int expectedGems,
                                                    CancellationToken ct)
    {
        var sid = await EnsureSessionIdAsync(ct);
        await WaitTurnAsync(SellGap, ct);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{Community}/profiles/{steamId}/ajaxgrindintogoo/")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["sessionid"] = sid,
                    ["appid"] = gemAppId.ToString(),
                    ["assetid"] = assetId.ToString(),
                    ["contextid"] = contextId,
                    ["goo_value_expected"] = expectedGems.ToString(),
                }),
            };
            req.Headers.Referrer = new Uri($"{Community}/profiles/{steamId}/inventory/");
            req.Headers.Add("Origin", Community);

            using var resp = await http.SendAsync(req, ct);
            ThrowIfUnauthorized(resp);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                throw new SteamIdleException(SteamIdleError.MarketRateLimited);
            var body = await resp.Content.ReadAsStringAsync(ct);
            try
            {
                using var doc = JsonDocument.Parse(body);
                var r = doc.RootElement;
                var ok = IsTrue(r, "success");
                if (!ok)
                    sessionId = null;
                return new SellResult(ok, false, Str(r, "message"));
            }
            catch (JsonException)
            {
                resp.EnsureSuccessStatusCode();
                return new SellResult(false, false, $"HTTP {(int)resp.StatusCode}");
            }
        }
        finally
        {
            lastMarketCall = DateTime.UtcNow;
            marketLock.Release();
        }
    }

    // ---------------------------------------------------------------- Venta

    /// <summary>
    /// Publica una unidad en el mercado. <paramref name="sellerPrice"/> es lo que recibe el vendedor
    /// (sin comisiones), en centavos de la moneda de la billetera.
    /// </summary>
    public async Task<SellResult> SellAsync(uint appId, string contextId, ulong assetId, long sellerPrice, CancellationToken ct)
    {
        var sid = await EnsureSessionIdAsync(ct);
        await WaitTurnAsync(SellGap, ct);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{Community}/market/sellitem/")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["sessionid"] = sid,
                    ["appid"] = appId.ToString(),
                    ["contextid"] = contextId,
                    ["assetid"] = assetId.ToString(),
                    ["amount"] = "1",
                    ["price"] = sellerPrice.ToString(),
                }),
            };
            req.Headers.Referrer = new Uri($"{Community}/profiles/{steamId}/inventory/");
            req.Headers.Add("Origin", Community);

            using var resp = await http.SendAsync(req, ct);
            ThrowIfUnauthorized(resp);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                throw new SteamIdleException(SteamIdleError.MarketRateLimited);

            // Steam contesta con JSON tambien cuando rechaza la venta (a veces con codigo 502).
            var body = await resp.Content.ReadAsStringAsync(ct);
            try
            {
                using var doc = JsonDocument.Parse(body);
                var r = doc.RootElement;
                var ok = IsTrue(r, "success");
                var confirm = IsTrue(r, "requires_confirmation") || IsTrue(r, "needs_mobile_confirmation")
                              || IsTrue(r, "needs_email_confirmation");
                if (!ok)
                    sessionId = null; // por si el sessionid quedo viejo
                return new SellResult(ok, confirm, Str(r, "message"));
            }
            catch (JsonException)
            {
                resp.EnsureSuccessStatusCode();
                return new SellResult(false, false, $"HTTP {(int)resp.StatusCode}");
            }
        }
        finally
        {
            lastMarketCall = DateTime.UtcNow;
            marketLock.Release();
        }
    }

    // ---------------------------------------------------------------- Ayudas del mercado

    /// <summary>Espera su turno: una consulta al mercado a la vez y con pausa entre una y otra.</summary>
    async Task WaitTurnAsync(TimeSpan gap, CancellationToken ct)
    {
        await marketLock.WaitAsync(ct);
        var wait = lastMarketCall + gap - DateTime.UtcNow;
        if (wait > TimeSpan.Zero)
        {
            try { await Task.Delay(wait, ct); }
            catch { marketLock.Release(); throw; }
        }
    }

    /// <summary>
    /// Consultas livianas (ofertas, valor en gemas): hasta 4 a la vez y sin esperar detras de las
    /// ventas. Steam casi no las limita; si contesta 429 se tira MarketRateLimited.
    /// </summary>
    async Task<string> QuickGetAsync(string url, Action<HttpRequestMessage> setup, CancellationToken ct)
    {
        await quickLock.WaitAsync(ct);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            setup(req);
            using var resp = await http.SendAsync(req, ct);
            ThrowIfUnauthorized(resp);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                throw new SteamIdleException(SteamIdleError.MarketRateLimited);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync(ct);
        }
        finally
        {
            quickLock.Release();
        }
    }

    /// <summary>
    /// GET al mercado respetando la pausa. Si Steam contesta 429 tira MarketRateLimited enseguida:
    /// la ventana decide cuanto esperar (y lo muestra) antes de reintentar.
    /// </summary>
    async Task<string> MarketGetAsync(string url, TimeSpan gap, CancellationToken ct)
    {
        await WaitTurnAsync(gap, ct);
        try
        {
            using var resp = await http.GetAsync(url, ct);
            ThrowIfUnauthorized(resp);
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
                throw new SteamIdleException(SteamIdleError.MarketRateLimited);
            resp.EnsureSuccessStatusCode();
            return await resp.Content.ReadAsStringAsync(ct);
        }
        finally
        {
            lastMarketCall = DateTime.UtcNow;
            marketLock.Release();
        }
    }
}
