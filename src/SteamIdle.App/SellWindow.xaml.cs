using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SteamIdle.Core;

namespace SteamIdle.App;

/// <summary>
/// Vender cromos y skins grises de CS2 a la mejor oferta de compra (venta instantanea), y convertir
/// en gemas los cromos que no se pueden vender (no estan en el mercado o valen menos que el minimo).
/// Los precios se cargan en segundo plano: se puede vender lo que ya tiene precio sin esperar al resto.
/// </summary>
public partial class SellWindow : Window
{
    /// <summary>Consultas livianas en paralelo (ofertas y valor en gemas).</summary>
    const int Workers = 4;

    readonly SteamIdleEngine engine;
    readonly ObservableCollection<SellRow> rows = [];
    readonly Dictionary<FrameworkElement, Action> dynamicTexts = [];

    WalletInfo? wallet;
    bool loading;
    CancellationTokenSource? priceCts;   // consulta de precios (segundo plano)
    CancellationTokenSource? actionCts;  // venta o conversion a gemas

    public SellWindow(SteamIdleEngine engine)
    {
        InitializeComponent();
        this.engine = engine;
        ItemsGrid.ItemsSource = rows;

        Loc.Instance.LanguageChanged += OnLanguageChanged;
        Loaded += async (_, _) => await LoadAsync();
        StateChanged += (_, _) =>
            RootBorder.BorderThickness = new Thickness(WindowState == WindowState.Maximized ? 7 : 1);
        Closing += (_, _) =>
        {
            priceCts?.Cancel();
            actionCts?.Cancel();
        };
        Closed += (_, _) => Loc.Instance.LanguageChanged -= OnLanguageChanged;
        UpdateButtons();
        UpdateSummary();
    }

    string Fmt(long cents) => Money.Format(cents, wallet);

    // ================================================================ Textos

    void SetText(TextBlock target, Func<string> text)
    {
        void Apply() => target.Text = text();
        dynamicTexts[target] = Apply;
        Apply();
    }

    void ClearText(TextBlock target)
    {
        dynamicTexts.Remove(target);
        target.Text = "";
    }

    /// <summary>La consulta de precios solo escribe en la barra si no hay una venta en curso.</summary>
    void SetPriceStatus(Func<string> text)
    {
        if (actionCts is null)
            SetText(StatusText, text);
    }

    void OnLanguageChanged()
    {
        foreach (var apply in dynamicTexts.Values.ToList())
            apply();
        foreach (var row in rows)
            row.RefreshTexts();
        UpdateSummary();
    }

    // ================================================================ Inventario

    async void OnLoadClick(object sender, RoutedEventArgs e) => await LoadAsync();

    async Task LoadAsync()
    {
        if (loading || priceCts is not null || actionCts is not null)
            return;
        loading = true;
        UpdateButtons();
        foreach (var r in rows)
            r.PropertyChanged -= OnRowChanged;
        rows.Clear();
        ClearText(EmptyText);
        UpdateSummary();
        try
        {
            if (wallet is null)
            {
                SetText(StatusText, () => Loc.T("Sell_LoadingWallet"));
                wallet = await engine.GetWalletAsync();
                SetText(WalletText, () => Loc.F("Sell_Wallet", Fmt(wallet.MinBuyerPrice)));
            }

            SetText(StatusText, () => Loc.T("Sell_LoadingInventory"));
            var items = await engine.GetSellableItemsAsync(CardsBox.IsChecked == true, CsBox.IsChecked == true);
            foreach (var item in items.OrderBy(i => i.Kind).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var row = new SellRow(item, Fmt);
                row.PropertyChanged += OnRowChanged;
                rows.Add(row);
            }

            var units = items.Sum(i => i.Count);
            SetText(StatusText, () => Loc.F("Sell_Loaded", rows.Count, units));
            if (rows.Count == 0)
                SetText(EmptyText, () => Loc.T("Sell_Empty"));
        }
        catch (Exception ex)
        {
            SetText(EmptyText, () => Loc.F("Sell_LoadFailed", Loc.Describe(ex)));
            ClearText(StatusText);
        }
        finally
        {
            loading = false;
            UpdateButtons();
            UpdateSummary();
        }

        // Con el inventario cargado, los precios se buscan solos y en segundo plano.
        if (rows.Count > 0)
            await CheckPricesAsync();
    }

    // ================================================================ Precios y gemas

    async void OnPricesClick(object sender, RoutedEventArgs e) => await CheckPricesAsync();

    async Task CheckPricesAsync()
    {
        if (loading || priceCts is not null || actionCts is not null || rows.Count == 0)
            return;

        // Primero lo que falta; si no falta nada, se vuelven a consultar todos los que se pueden vender.
        var offers = rows.Where(r => r.NeedsPrice).ToList();
        if (offers.Count == 0 && !rows.Any(r => r.NeedsGemValue))
            offers = rows.Where(r => r.Item.Marketable && r.Count > 0
                                     && r.State is SellState.Priced or SellState.SellFailed or SellState.Listed).ToList();

        priceCts = new CancellationTokenSource();
        var ct = priceCts.Token;
        UpdateButtons();
        try
        {
            // 1) Ofertas de compra.
            await RunPassAsync(offers, "Sell_PricesProgress", async (row, c) =>
            {
                row.SetLoading();
                try
                {
                    row.SetPrice(await engine.GetPriceAsync(row.Item, c));
                }
                catch (Exception ex) when (ex is OperationCanceledException
                                           or SteamIdleException { Error: SteamIdleError.MarketRateLimited })
                {
                    row.ClearLoading();
                    throw;
                }
                catch (Exception ex)
                {
                    row.SetPriceFailed(Loc.Describe(ex));
                }
            }, ct);

            // 2) Cuantas gemas dan los cromos que no se venden.
            var gems = rows.Where(r => r.NeedsGemValue).ToList();
            await RunPassAsync(gems, "Sell_GemsProgress", async (row, c) =>
            {
                try
                {
                    row.SetGemValue(await engine.GetGemValueAsync(row.Item, c));
                }
                catch (Exception ex) when (ex is not OperationCanceledException
                                           and not SteamIdleException { Error: SteamIdleError.MarketRateLimited })
                {
                    // Sin dato: queda para la proxima consulta.
                }
            }, ct);
        }
        finally
        {
            foreach (var r in rows.Where(r => r.State == SellState.Loading))
                r.ClearLoading();
            var stopped = ct.IsCancellationRequested;
            priceCts.Dispose();
            priceCts = null;
            UpdateButtons();
            UpdateSummary();

            if (stopped)
                SetPriceStatus(() => Loc.T("Sell_PricesStopped"));
            else
            {
                var sellable = rows.Count(r => r.IsSellable);
                var gemable = rows.Count(r => r.CanBecomeGems);
                SetPriceStatus(() => Loc.F("Sell_PricesDone", sellable, gemable));
            }
        }
    }

    /// <summary>
    /// Corre <paramref name="work"/> sobre cada fila con varias consultas a la vez. Si Steam pide una
    /// pausa (429), todas esperan (1, 2, 4 y despues 5 min) mostrando la cuenta regresiva y se reintenta.
    /// </summary>
    async Task RunPassAsync(List<SellRow> targets, string progressKey,
                            Func<SellRow, CancellationToken, Task> work, CancellationToken ct)
    {
        if (targets.Count == 0)
            return;
        var queue = new Queue<SellRow>(targets);
        var done = 0;
        var strikes = 0;
        var pauseUntil = DateTime.MinValue;
        Task? countdown = null;

        async Task Worker()
        {
            while (!ct.IsCancellationRequested)
            {
                var wait = pauseUntil - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, ct);
                    continue;
                }
                if (!queue.TryDequeue(out var row))
                    return;
                try
                {
                    await work(row, ct);
                    strikes = 0;
                    var n = ++done;
                    SetPriceStatus(() => Loc.F(progressKey, n, targets.Count));
                    UpdateSummary();
                }
                catch (SteamIdleException ex) when (ex.Error == SteamIdleError.MarketRateLimited)
                {
                    queue.Enqueue(row);
                    if (DateTime.UtcNow >= pauseUntil)
                    {
                        pauseUntil = DateTime.UtcNow + TimeSpan.FromSeconds(Math.Min(60 << Math.Min(strikes, 3), 300));
                        strikes++;
                        if (countdown is null || countdown.IsCompleted)
                            countdown = CountdownAsync(() => pauseUntil, () => done, targets.Count, ct);
                    }
                }
            }
        }

        try
        {
            await Task.WhenAll(Enumerable.Range(0, Workers).Select(_ => Worker()));
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Muestra cuanto falta para reintentar mientras Steam tiene pausadas las consultas.</summary>
    async Task CountdownAsync(Func<DateTime> until, Func<int> done, int total, CancellationToken ct)
    {
        try
        {
            while (DateTime.UtcNow < until())
            {
                var left = until() - DateTime.UtcNow;
                var text = $"{(int)left.TotalMinutes}:{left.Seconds:00}";
                var n = done();
                SetPriceStatus(() => Loc.F("Sell_RateWait", text, n, total));
                await Task.Delay(1000, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    // ================================================================ Seleccion

    void OnCheckSellableClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in rows)
            row.IsChecked = row.IsSellable;
        UpdateSummary();
    }

    void OnCheckGemsClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in rows)
            row.IsChecked = row.CanBecomeGems;
        UpdateSummary();
    }

    void OnUncheckClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in rows)
            row.IsChecked = false;
        UpdateSummary();
    }

    void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SellRow.IsChecked) or nameof(SellRow.TotalReceive) or nameof(SellRow.IsSellable)
            or nameof(SellRow.TotalGems) or nameof(SellRow.CanBecomeGems))
            Dispatcher.BeginInvoke(UpdateSummary, DispatcherPriority.Background);
    }

    void UpdateSummary()
    {
        var sell = rows.Where(r => r.IsChecked && r.IsSellable).ToList();
        var gems = rows.Where(r => r.IsChecked && r.CanBecomeGems).ToList();
        var sellUnits = sell.Sum(r => r.Count);
        var total = sell.Sum(r => r.TotalReceive);
        var gemUnits = gems.Sum(r => r.Count);
        var gemTotal = gems.Sum(r => r.TotalGems);
        SetText(SummaryText, () => Loc.F("Sell_Summary", sellUnits, Fmt(total), gemUnits, gemTotal.ToString("N0")));
    }

    /// <summary>Clic en cualquier parte de la fila marca/desmarca el objeto.</summary>
    void OnGridClick(object sender, MouseButtonEventArgs e)
    {
        var node = e.OriginalSource as DependencyObject;
        while (node is not null and not DataGridRow)
        {
            if (node is CheckBox or DataGridColumnHeader or ScrollBar)
                return;
            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        if (node is DataGridRow { Item: SellRow row })
            row.IsChecked = !row.IsChecked;
    }

    // ================================================================ Venta

    async void OnSellClick(object sender, RoutedEventArgs e)
    {
        if (loading || actionCts is not null)
            return;
        var targets = rows.Where(r => r.IsChecked && r.IsSellable).ToList();
        if (targets.Count == 0)
        {
            SetText(StatusText, () => Loc.T("Sell_NothingSellable"));
            return;
        }

        var units = targets.Sum(r => r.Count);
        var total = targets.Sum(r => r.TotalReceive);
        if (!ConfirmDialog.Ask(this,
                Loc.F("Sell_ConfirmTitle", units),
                Loc.F("Sell_ConfirmBody", units, Fmt(total)),
                Loc.T("Sell_ConfirmHint"),
                Loc.T("Sell_ConfirmButton"),
                danger: false))
            return;

        var needConfirm = false;
        var (done, stopReason, canceled) = await RunActionAsync(targets, units, "Sell_Progress",
            row => row.Price!.SellerReceives,
            (row, i, n) => row.SetSelling(i, n),
            async (row, asset, price, ct) =>
            {
                var result = await engine.SellAsync(row.Item, asset, price, ct);
                if (result.Success)
                {
                    row.UnitListed(asset, result.NeedsConfirmation);
                    needConfirm |= result.NeedsConfirmation;
                }
                return result;
            },
            (row, failure) => row.FinishSelling(failure));

        if (stopReason is not null)
            SetText(StatusText, () => Loc.F("Sell_Failed", stopReason));
        else if (done == 0 && canceled)
            SetText(StatusText, () => Loc.T("Sell_Stopped"));
        else
            SetText(StatusText, () => Loc.F(needConfirm ? "Sell_Done" : "Sell_DoneNoConfirm", done));
    }

    // ================================================================ Gemas

    async void OnGemsClick(object sender, RoutedEventArgs e)
    {
        if (loading || actionCts is not null)
            return;
        var targets = rows.Where(r => r.IsChecked && r.CanBecomeGems).ToList();
        if (targets.Count == 0)
        {
            SetText(StatusText, () => Loc.T("Gems_Nothing"));
            return;
        }

        var units = targets.Sum(r => r.Count);
        var total = targets.Sum(r => r.TotalGems);
        if (!ConfirmDialog.Ask(this,
                Loc.F("Gems_ConfirmTitle", units),
                Loc.F("Gems_ConfirmBody", units, total.ToString("N0")),
                Loc.T("Gems_ConfirmHint"),
                Loc.T("Gems_ConfirmButton"),
                danger: true))
            return;

        var gemsReceived = 0L;
        var (done, stopReason, canceled) = await RunActionAsync(targets, units, "Gems_Progress",
            row => row.GemValue,
            (row, i, n) => row.SetConverting(i, n),
            async (row, asset, gems, ct) =>
            {
                var result = await engine.ConvertToGemsAsync(row.Item, asset, (int)gems, ct);
                if (result.Success)
                {
                    row.UnitConverted(asset, (int)gems);
                    gemsReceived += gems;
                }
                return result;
            },
            (row, failure) => row.FinishConverting(failure));

        if (stopReason is not null)
            SetText(StatusText, () => Loc.F("Gems_Failed", stopReason));
        else if (done == 0 && canceled)
            SetText(StatusText, () => Loc.T("Sell_Stopped"));
        else
        {
            var gemsText = gemsReceived.ToString("N0");
            SetText(StatusText, () => Loc.F("Gems_Done", done, gemsText));
        }
    }

    // ================================================================ Retirar publicaciones

    /// <summary>
    /// Retira tus publicaciones de cromos y skins grises (por ejemplo, las que quedaron caras y no se
    /// venden). Los objetos vuelven al inventario y se vuelve a leer, para publicarlos bien.
    /// </summary>
    async void OnRemoveListingsClick(object sender, RoutedEventArgs e)
    {
        if (loading || actionCts is not null)
            return;
        priceCts?.Cancel();

        actionCts = new CancellationTokenSource();
        var ct = actionCts.Token;
        UpdateButtons();
        var removed = 0;
        var failed = 0;
        var reload = false;
        try
        {
            SetText(StatusText, () => Loc.T("Listings_Loading"));
            var listings = await engine.GetMyListingsAsync(ct);
            if (listings.Count == 0)
            {
                SetText(StatusText, () => Loc.T("Listings_None"));
                return;
            }

            var count = listings.Count;
            if (!ConfirmDialog.Ask(this,
                    Loc.F("Listings_ConfirmTitle", count),
                    Loc.F("Listings_ConfirmBody", count),
                    Loc.T("Listings_ConfirmHint"),
                    Loc.T("Listings_ConfirmButton"),
                    danger: false))
            {
                ClearText(StatusText);
                return;
            }

            string? lastError = null;
            foreach (var l in listings)
            {
                if (ct.IsCancellationRequested)
                    break;
                var n = removed + failed + 1;
                SetText(StatusText, () => Loc.F("Listings_Progress", n, count));
                if (await engine.RemoveListingAsync(l, ct) is { } error)
                {
                    lastError = error;
                    if (++failed >= 3 && removed == 0)
                        break;
                }
                else
                    removed++;
            }
            reload = removed > 0;
            var (r, f) = (removed, failed);
            if (lastError is null)
                SetText(StatusText, () => Loc.F("Listings_Done", r, f));
            else
                SetText(StatusText, () => Loc.F("Listings_DoneError", r, f, lastError));
        }
        catch (OperationCanceledException)
        {
            reload = removed > 0;
            SetText(StatusText, () => Loc.T("Sell_Stopped"));
        }
        catch (Exception ex)
        {
            reload = removed > 0;
            SetText(StatusText, () => Loc.F("Listings_Failed", Loc.Describe(ex)));
        }
        finally
        {
            actionCts.Dispose();
            actionCts = null;
            UpdateButtons();
        }

        // Los objetos retirados vuelven al inventario: se lee de nuevo (y se buscan los precios).
        if (reload)
        {
            await WaitForPricesToStopAsync();
            await LoadAsync();
        }
    }

    async Task WaitForPricesToStopAsync()
    {
        while (priceCts is not null)
            await Task.Delay(100);
    }

    // ================================================================ Acciones (vender / gemas)

    /// <summary>
    /// Recorre cada unidad de cada fila. Corta una fila al primer rechazo, y todo si las dos primeras
    /// filas fallan sin hacer nada (seguramente es un problema de la cuenta) o si Steam limita.
    /// </summary>
    async Task<(int Done, string? StopReason, bool Canceled)> RunActionAsync(
        List<SellRow> targets, int units, string progressKey,
        Func<SellRow, long> valueOf,
        Action<SellRow, int, int> markWorking,
        Func<SellRow, ulong, long, CancellationToken, Task<SellResult>> act,
        Action<SellRow, string?> finish)
    {
        actionCts = new CancellationTokenSource();
        var ct = actionCts.Token;
        UpdateButtons();
        var done = 0;
        var failedRows = 0;
        string? stopReason = null;
        try
        {
            foreach (var row in targets)
            {
                if (ct.IsCancellationRequested || stopReason is not null)
                    break;

                var value = valueOf(row);
                var assets = row.Item.AssetIds.ToList();
                string? failure = null;
                var rowDone = 0;
                for (var i = 0; i < assets.Count && !ct.IsCancellationRequested; i++)
                {
                    markWorking(row, i + 1, assets.Count);
                    var n = done + 1;
                    SetText(StatusText, () => Loc.F(progressKey, n, units));
                    try
                    {
                        var result = await act(row, assets[i], value, ct);
                        if (!result.Success)
                        {
                            failure = string.IsNullOrWhiteSpace(result.Message) ? Loc.T("Sell_Rejected") : result.Message;
                            break;
                        }
                        done++;
                        rowDone++;
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        failure = Loc.Describe(ex);
                        if (ex is SteamIdleException { Error: SteamIdleError.MarketRateLimited })
                            stopReason = failure;
                        break;
                    }
                }
                finish(row, failure);

                if (failure is not null && rowDone == 0 && done == 0 && ++failedRows >= 2)
                    stopReason = failure;
            }
        }
        finally
        {
            actionCts.Dispose();
            actionCts = null;
            UpdateButtons();
            UpdateSummary();
        }
        return (done, stopReason, ct.IsCancellationRequested);
    }

    // ================================================================ Ayudas

    void UpdateButtons()
    {
        var pricing = priceCts is not null;
        var acting = actionCts is not null;
        LoadButton.IsEnabled = CardsBox.IsEnabled = CsBox.IsEnabled = !loading && !pricing && !acting;
        PricesButton.IsEnabled = !loading && !pricing && !acting;
        SellButton.IsEnabled = GemsButton.IsEnabled = RemoveListingsButton.IsEnabled = !loading && !acting;
        CheckSellableButton.IsEnabled = CheckGemsButton.IsEnabled = UncheckButton.IsEnabled = !loading && !acting;
        StopButton.Visibility = pricing || acting ? Visibility.Visible : Visibility.Collapsed;
        StopButton.IsEnabled = true;
    }

    void OnStopClick(object sender, RoutedEventArgs e)
    {
        // Si hay una venta en curso se corta eso; si no, la consulta de precios.
        if (actionCts is not null)
            actionCts.Cancel();
        else
            priceCts?.Cancel();
        StopButton.IsEnabled = false;
    }

    void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
