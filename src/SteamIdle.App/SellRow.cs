using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using SteamIdle.Core;

namespace SteamIdle.App;

/// <summary>Estado de una fila de la tabla de venta.</summary>
public enum SellState
{
    NoPrice,
    Loading,
    Priced,
    PriceFailed,
    Selling,
    Listed,
    SellFailed,
    Converting,
    Converted,
    ConvertFailed,
}

/// <summary>Una fila de la tabla de venta: un objeto (con todas sus unidades iguales).</summary>
public sealed class SellRow(MarketItem item, Func<long, string> money) : INotifyPropertyChanged
{
    bool isChecked;
    SellState state;
    MarketPrice? price;
    int? gemValue;
    string? error;
    int listed;
    int converted;
    int gemsReceived;
    bool needsConfirmation;
    int workIndex;
    int workTotal;

    public MarketItem Item { get; } = item;
    public string Name => Item.Name;
    public string? IconUrl => Item.IconUrl;
    public int Count => Item.Count;

    public string KindText => Loc.T(Item.Kind switch
    {
        MarketItemKind.FoilCard => "Kind_Foil",
        MarketItemKind.CsSkin => "Kind_CsSkin",
        _ => "Kind_Card",
    });

    /// <summary>Segunda linea debajo del nombre: tipo y juego.</summary>
    public string SubText => Item.TypeText is { Length: > 0 } t ? $"{KindText} · {t}" : KindText;

    public bool IsChecked
    {
        get => isChecked;
        set => Set(ref isChecked, value);
    }

    public SellState State
    {
        get => state;
        private set
        {
            if (Set(ref state, value))
                Changed(nameof(StatusText), nameof(IsSellable), nameof(IsBad), nameof(IsDone),
                        nameof(CanBecomeGems), nameof(TotalGems), nameof(GemText));
        }
    }

    public MarketPrice? Price => price;

    /// <summary>Hace falta consultar la oferta (los que no se pueden vender no se consultan).</summary>
    public bool NeedsPrice => Item.Marketable && Count > 0 && state is SellState.NoPrice or SellState.PriceFailed;

    /// <summary>Se puede vender al instante y quedan unidades.</summary>
    public bool IsSellable => Item.Marketable && price?.Status == PriceStatus.Sellable && Count > 0
                              && state is SellState.Priced or SellState.SellFailed or SellState.Listed;

    /// <summary>
    /// Cromo que no se puede vender al instante (o no se puede vender en el mercado) y que Steam
    /// deja convertir en gemas.
    /// </summary>
    public bool CanBecomeGems =>
        Item.CanBecomeGems && gemValue > 0 && Count > 0
        && (!Item.Marketable || price?.Status is PriceStatus.BelowMinimum or PriceStatus.NoBuyers)
        && state is SellState.NoPrice or SellState.Priced or SellState.ConvertFailed or SellState.Converted;

    /// <summary>Hace falta preguntar cuantas gemas da (solo para los que no se venden).</summary>
    public bool NeedsGemValue =>
        Item.CanBecomeGems && gemValue is null && Count > 0
        && (!Item.Marketable || price?.Status is PriceStatus.BelowMinimum or PriceStatus.NoBuyers);

    public int GemValue => gemValue ?? 0;
    public long TotalGems => CanBecomeGems ? (long)GemValue * Count : 0;
    public string GemText => CanBecomeGems ? TotalGems.ToString("N0", CultureInfo.CurrentCulture) : "—";

    public bool IsBad => state is SellState.PriceFailed or SellState.SellFailed or SellState.ConvertFailed
                         || state == SellState.Priced && price?.Status != PriceStatus.Sellable && !CanBecomeGems;

    public bool IsDone => state is SellState.Listed or SellState.Converted;

    /// <summary>Para ordenar por oferta (lo que paga el comprador).</summary>
    public long OfferValue => price?.Status == PriceStatus.Sellable ? price.BuyerPrice : -1;

    public string OfferText => price?.Status == PriceStatus.Sellable ? money(price.BuyerPrice) : "—";

    public string ReceiveText => price?.Status == PriceStatus.Sellable ? money(price.SellerReceives) : "—";

    /// <summary>Lo que recibis vendiendo todas las unidades que quedan.</summary>
    public long TotalReceive => IsSellable ? price!.SellerReceives * Count : 0;

    public string StatusText => state switch
    {
        SellState.Loading => Loc.T("State_Loading"),
        SellState.PriceFailed => Loc.F("State_PriceFailed", error),
        SellState.Selling => Loc.F("State_Selling", workIndex, workTotal),
        SellState.Listed => Loc.F(needsConfirmation ? "State_ListedConfirm" : "State_Listed", listed),
        SellState.SellFailed => Loc.F("State_SellFailed", error),
        SellState.Converting => Loc.F("State_Converting", workIndex, workTotal),
        SellState.Converted => Loc.F("State_Converted", converted, gemsReceived),
        SellState.ConvertFailed => Loc.F("State_ConvertFailed", error),
        SellState.NoPrice when !Item.Marketable => Loc.T(Item.CanBecomeGems ? "State_NotMarketable" : "State_NotMarketableNoGems"),
        SellState.NoPrice => Loc.T("State_NoPrice"),
        _ => price?.Status switch
        {
            PriceStatus.Sellable => Loc.T("State_Sellable"),
            PriceStatus.NoBuyers => Loc.T(CanBecomeGems ? "State_NoBuyersGems" : "State_NoBuyers"),
            _ => Loc.F(CanBecomeGems ? "State_BelowGems" : "State_Below", money(price?.BuyerPrice ?? 0)),
        },
    };

    public void SetLoading() => State = SellState.Loading;

    /// <summary>Se corto la consulta: vuelve a como estaba antes.</summary>
    public void ClearLoading() => State = price is null ? SellState.NoPrice : SellState.Priced;

    public void SetPrice(MarketPrice p)
    {
        price = p;
        error = null;
        Changed(nameof(Price), nameof(OfferText), nameof(ReceiveText), nameof(OfferValue), nameof(TotalReceive),
                nameof(NeedsGemValue));
        State = SellState.Priced;
        Changed(nameof(StatusText), nameof(IsSellable), nameof(IsBad), nameof(CanBecomeGems), nameof(TotalGems),
                nameof(GemText));
        if (p.Status != PriceStatus.Sellable)
            IsChecked = false;
    }

    public void SetPriceFailed(string message)
    {
        error = message;
        State = SellState.PriceFailed;
        IsChecked = false;
    }

    public void SetGemValue(int? value)
    {
        gemValue = value ?? 0;
        Changed(nameof(GemValue), nameof(NeedsGemValue), nameof(CanBecomeGems), nameof(TotalGems), nameof(GemText),
                nameof(StatusText), nameof(IsBad));
    }

    public void SetSelling(int index, int total)
    {
        workIndex = index;
        workTotal = total;
        if (state == SellState.Selling)
            Changed(nameof(StatusText));
        State = SellState.Selling;
    }

    /// <summary>Se publico una unidad: deja de contarse como disponible.</summary>
    public void UnitListed(ulong assetId, bool confirm)
    {
        Item.AssetIds.Remove(assetId);
        listed++;
        needsConfirmation |= confirm;
        Changed(nameof(Count), nameof(TotalReceive));
    }

    public void FinishSelling(string? failure)
    {
        if (failure is not null)
        {
            error = failure;
            State = SellState.SellFailed;
        }
        else
            State = listed > 0 ? SellState.Listed : SellState.Priced;
        if (Count == 0)
            IsChecked = false;
        Changed(nameof(StatusText), nameof(IsSellable));
    }

    public void SetConverting(int index, int total)
    {
        workIndex = index;
        workTotal = total;
        if (state == SellState.Converting)
            Changed(nameof(StatusText));
        State = SellState.Converting;
    }

    /// <summary>Una unidad se convirtio en gemas.</summary>
    public void UnitConverted(ulong assetId, int gems)
    {
        Item.AssetIds.Remove(assetId);
        converted++;
        gemsReceived += gems;
        Changed(nameof(Count), nameof(TotalGems), nameof(GemText));
    }

    public void FinishConverting(string? failure)
    {
        if (failure is not null)
        {
            error = failure;
            State = SellState.ConvertFailed;
        }
        else
            State = converted > 0 ? SellState.Converted : price is null ? SellState.NoPrice : SellState.Priced;
        if (Count == 0)
            IsChecked = false;
        Changed(nameof(StatusText), nameof(CanBecomeGems), nameof(TotalGems), nameof(GemText));
    }

    public void RefreshTexts() =>
        Changed(nameof(StatusText), nameof(KindText), nameof(SubText), nameof(OfferText), nameof(ReceiveText),
                nameof(GemText));

    public event PropertyChangedEventHandler? PropertyChanged;

    bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Changed(name);
        return true;
    }

    void Changed(params string?[] names)
    {
        foreach (var n in names)
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}

/// <summary>Formato de montos en la moneda de la billetera de Steam.</summary>
internal static class Money
{
    static string Symbol(int currency) => currency switch
    {
        1 => "US$",
        2 => "£",
        3 => "€",
        5 => "₽",
        7 => "R$",
        17 => "₺",
        20 => "CA$",
        21 => "A$",
        23 => "¥",
        25 => "CLP$",
        26 => "S/",
        27 => "COL$",
        34 => "ARS$",
        37 => "MX$",
        40 => "CR₡",
        41 => "$U",
        _ => "¤",
    };

    public static string Format(long cents, WalletInfo? wallet)
    {
        var symbol = wallet is null ? "" : Symbol(wallet.Currency) + " ";
        var amount = cents / 100m;
        var text = wallet?.WholeUnits == true && cents % 100 == 0
            ? amount.ToString("N0", CultureInfo.CurrentCulture)
            : amount.ToString("N2", CultureInfo.CurrentCulture);
        return symbol + text;
    }
}
