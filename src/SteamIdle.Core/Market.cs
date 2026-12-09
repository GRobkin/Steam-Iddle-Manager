namespace SteamIdle.Core;

/// <summary>Que tipo de objeto vendible es.</summary>
public enum MarketItemKind
{
    /// <summary>Cromo comun de Steam.</summary>
    Card,
    /// <summary>Cromo brillante (foil).</summary>
    FoilCard,
    /// <summary>Skin de CS2 de grado consumidor (las grises).</summary>
    CsSkin,
}

/// <summary>
/// Un objeto del inventario que se puede vender. Si hay varios iguales
/// (mismo nombre de mercado) se agrupan y <see cref="AssetIds"/> tiene uno por unidad.
/// </summary>
public sealed class MarketItem
{
    public required uint AppId { get; init; }
    public required string ContextId { get; init; }
    public required string MarketHashName { get; init; }
    public required string Name { get; init; }

    /// <summary>Descripcion corta de Steam, por ejemplo "Counter-Strike 2 Trading Card".</summary>
    public string? TypeText { get; init; }

    public string? IconUrl { get; init; }
    public required MarketItemKind Kind { get; init; }

    /// <summary>
    /// Se puede vender en el mercado. Los cromos que no (por ejemplo, de juegos que te regalaron o
    /// recien conseguidos) igual se pueden convertir en gemas.
    /// </summary>
    public bool Marketable { get; init; } = true;

    /// <summary>Datos para convertirlo en gemas (salen de la accion "Convertir en gemas" del inventario).</summary>
    public uint GemAppId { get; init; }
    public int GemItemType { get; init; }
    public int GemBorder { get; init; }
    public bool CanBecomeGems => GemAppId != 0;

    public List<ulong> AssetIds { get; } = [];
    public int Count => AssetIds.Count;
}

/// <summary>Moneda y comisiones del mercado para esta cuenta (salen de la pagina de inventario).</summary>
public sealed record WalletInfo(
    int Currency,
    string? Country,
    long Increment,
    long MarketMinimum,
    double SteamFeeRate,
    double PublisherFeeRate)
{
    /// <summary>Lo minimo que puede pagar un comprador: precio minimo + dos comisiones minimas.</summary>
    public long MinBuyerPrice => 3 * MarketMinimum;

    /// <summary>La moneda solo usa unidades enteras (por ejemplo el peso uruguayo en el mercado).</summary>
    public bool WholeUnits => Increment >= 100;
}

public enum PriceStatus
{
    /// <summary>Hay compradores que pagan mas que el minimo: se vende al instante.</summary>
    Sellable,
    /// <summary>
    /// La mejor oferta aparece en el minimo de la moneda. En monedas como el peso uruguayo eso suele
    /// ser una oferta menor redondeada hacia arriba: publicarlo ahi no se vende al instante.
    /// </summary>
    BelowMinimum,
    /// <summary>No hay ofertas de compra.</summary>
    NoBuyers,
}

/// <summary>
/// Precio de venta instantanea. Los montos van en centavos de la moneda de la billetera.
/// <see cref="BuyerPrice"/> es lo que paga el comprador y <see cref="SellerReceives"/> lo que te queda.
/// </summary>
public sealed record MarketPrice(PriceStatus Status, long BuyerPrice, long SellerReceives);

/// <summary>Una publicacion tuya en el mercado.</summary>
public sealed record MyListing(string ListingId, string Name, long BuyerPrice);

/// <summary>Resultado de publicar una unidad en el mercado (o de convertirla en gemas).</summary>
public sealed record SellResult(bool Success, bool NeedsConfirmation, string? Message);

/// <summary>
/// Comisiones del mercado, copiadas de como las calcula la pagina de Steam
/// (redondeo al incremento de la moneda y minimo por comision).
/// </summary>
public static class MarketFees
{
    public readonly record struct Breakdown(long SellerPrice, long SteamFee, long PublisherFee)
    {
        public long BuyerPrice => SellerPrice + SteamFee + PublisherFee;
    }

    static long RoundTo(long value, long increment, bool ceil)
    {
        var result = value;
        if (increment > 1)
        {
            var q = value / (double)increment;
            var sign = q < 0 ? -1 : 1;
            var abs = Math.Abs(q);
            result = sign * (long)(ceil ? Math.Ceiling(abs) : Math.Floor(abs + 0.5)) * increment;
        }
        return Math.Max(result, increment);
    }

    static long Clamp(long value, long floor, long increment, bool ceil) =>
        value <= floor ? floor : RoundTo(value, increment, ceil);

    static long Fee(long price, double rate, long floor, long increment) =>
        rate <= 1e-5 ? 0 : Clamp((long)Math.Truncate(price * rate), floor, increment, ceil: false);

    /// <summary>Que paga el comprador si vos queres recibir <paramref name="sellerPrice"/>.</summary>
    public static Breakdown FromSellerPrice(long sellerPrice, WalletInfo w)
    {
        var floor = Math.Max(1, w.MarketMinimum);
        var inc = Math.Max(1, w.Increment);
        var price = Clamp(sellerPrice, floor, inc, ceil: true);
        return new Breakdown(price, Fee(price, w.SteamFeeRate, floor, inc), Fee(price, w.PublisherFeeRate, floor, inc));
    }

    /// <summary>Cuanto recibis si el comprador paga como mucho <paramref name="buyerPrice"/>.</summary>
    public static Breakdown FromBuyerPrice(long buyerPrice, WalletInfo w)
    {
        var floor = Math.Max(1, w.MarketMinimum);
        var inc = Math.Max(1, w.Increment);
        var cap = buyerPrice - 2 * floor;
        var estimate = Math.Min((long)Math.Truncate(buyerPrice / (1 + w.SteamFeeRate + w.PublisherFeeRate)), cap);

        var b = FromSellerPrice(estimate, w);
        for (var i = 0; i < 3 && b.BuyerPrice != buyerPrice; i++)
        {
            if (b.BuyerPrice < buyerPrice)
                b = FromSellerPrice(b.SellerPrice + inc, w);
            else
            {
                b = FromSellerPrice(b.SellerPrice - inc, w);
                break;
            }
        }
        // Nunca pasarse de lo que ofrece el comprador: si no, no se vende al instante.
        while (b.BuyerPrice > buyerPrice && b.SellerPrice > floor)
            b = FromSellerPrice(b.SellerPrice - inc, w);
        return b.SellerPrice < floor ? FromSellerPrice(floor, w) : b;
    }
}
