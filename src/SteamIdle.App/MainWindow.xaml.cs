using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using QRCoder;
using SteamIdle.Core;
using SteamKit2.Authentication;

namespace SteamIdle.App;

public partial class MainWindow : Window
{
    readonly SteamIdleEngine engine;
    readonly ObservableCollection<GameRow> rows = [];
    readonly Dictionary<uint, GameRow> rowsById = [];
    readonly ICollectionView view;
    readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(10) };

    CancellationTokenSource? qrCts;
    TaskCompletionSource<string>? guardTcs;
    bool loginBusy;
    bool privacyBusy;

    public MainWindow()
    {
        InitializeComponent();

        engine = new SteamIdleEngine(AppContext.BaseDirectory);
        engine.StateChanged += _ => Ui(UpdateStatusBar);
        engine.PlayingBlockedChanged += _ => Ui(UpdateStatusBar);
        engine.AccountChanged += () => Ui(UpdateAccount);
        engine.GamesChanged += () => Ui(SyncRows);
        engine.RunningChanged += () => Ui(SyncRunning);
        engine.Notice += msg => Ui(() => ShowNotice(msg));
        engine.SessionExpired += () => Ui(() =>
        {
            ShowLogin();
            LoginError.Text = "La sesión venció. Iniciá sesión de nuevo.";
        });

        GamesGrid.ItemsSource = rows;
        view = CollectionViewSource.GetDefaultView(rows);
        view.Filter = FilterRow;
        ApplySort(CardsColumn, ListSortDirection.Descending);

        noticeTimer.Tick += (_, _) => { NoticeText.Text = ""; noticeTimer.Stop(); };
        StateChanged += (_, _) => RootBorder.BorderThickness = new Thickness(WindowState == WindowState.Maximized ? 7 : 1);
        Loaded += OnLoaded;
        Closed += (_, _) => engine.Dispose();
    }

    void Ui(Action action) => Dispatcher.BeginInvoke(action);

    // ================================================================ Inicio

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ShowLogin(startQr: false);
        SetLoginBusy(true, "Conectando…");
        try
        {
            if (await engine.TryResumeSessionAsync())
            {
                await EnterMainAsync();
                return;
            }
        }
        catch (Exception ex)
        {
            LoginError.Text = "No se pudo conectar con Steam: " + ex.Message;
        }
        finally
        {
            SetLoginBusy(false);
        }
        StartQr();
    }

    void ShowLogin(bool startQr = true)
    {
        MainView.Visibility = Visibility.Collapsed;
        LoginView.Visibility = Visibility.Visible;
        AccountChip.Visibility = Visibility.Collapsed;
        LogoutButton.Visibility = Visibility.Collapsed;
        HideGuard();
        PassBox.Clear();
        LoginError.Text = "";

        WindowState = WindowState.Normal;
        ResizeMode = ResizeMode.NoResize;
        MinWidth = MinHeight = 0;
        Width = 520;
        Height = 620;
        CenterOnScreen();
        UpdateStatusBar();

        if (startQr)
            StartQr();
    }

    async Task EnterMainAsync()
    {
        qrCts?.Cancel();
        guardTcs?.TrySetCanceled();
        engine.RememberSession = RememberBox.IsChecked == true;

        LoginView.Visibility = Visibility.Collapsed;
        MainView.Visibility = Visibility.Visible;
        AccountChip.Visibility = Visibility.Visible;
        LogoutButton.Visibility = Visibility.Visible;

        ResizeMode = ResizeMode.CanResize;
        MinWidth = 700;
        MinHeight = 540;
        Width = 780;
        Height = 720;
        CenterOnScreen();

        UpdateAccount();
        UpdateStatusBar();
        GridEmptyText.Text = "Cargando biblioteca…";
        GridEmptyText.Visibility = Visibility.Visible;

        await Task.WhenAll(LoadPrivacyAsync(), LoadGamesAsync());
    }

    void CenterOnScreen()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
        Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
    }

    // ================================================================ Login con QR

    void StartQr()
    {
        qrCts?.Cancel();
        qrCts = new CancellationTokenSource();
        RunQrLoop(qrCts.Token);
    }

    async void RunQrLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                QrImage.Source = null;
                QrPlaceholder.Visibility = Visibility.Visible;
                await engine.LoginWithQrAsync(url => Ui(() => ShowQr(url)), ct);
                if (ct.IsCancellationRequested)
                    return;
                await EnterMainAsync();
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception)
            {
                if (ct.IsCancellationRequested)
                    return;
                QrImage.Source = null;
                QrHint.Text = "El código venció o se cortó la conexión. Generando otro…";
            }

            try { await Task.Delay(TimeSpan.FromSeconds(5), ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    void ShowQr(string url)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();

        QrImage.Source = image;
        QrPlaceholder.Visibility = Visibility.Collapsed;
        QrHint.Text = "Escaneálo con la app de Steam del celular. No tipeás contraseña.";
    }

    // ================================================================ Login con usuario y contrasena

    void OnPassKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            OnLoginClick(sender, e);
    }

    async void OnLoginClick(object sender, RoutedEventArgs e)
    {
        if (loginBusy)
            return;
        var user = UserBox.Text.Trim();
        var pass = PassBox.Password;
        if (user.Length == 0 || pass.Length == 0)
        {
            LoginError.Text = "Completá usuario y contraseña.";
            return;
        }

        SetLoginBusy(true, "Conectando…");
        var authenticator = new SteamGuardAuthenticator(
            deviceCode: wrong => AskGuardCode(wrong
                ? "El código no era correcto. Probá con el que aparece ahora en la app."
                : "Escribí el código de Steam Guard que aparece en la app de Steam del celular."),
            emailCode: (email, wrong) => AskGuardCode(wrong
                ? "El código no era correcto. Revisá el último correo de Steam."
                : $"Steam te mandó un código al correo ({email})."));
        try
        {
            await engine.LoginWithCredentialsAsync(user, pass, authenticator);
            await EnterMainAsync();
        }
        catch (AuthenticationException ex)
        {
            LoginError.Text = SteamLoginException.Describe(ex.Result);
        }
        catch (TaskCanceledException) when (guardTcs?.Task.IsCanceled == true)
        {
            LoginError.Text = "Inicio de sesión cancelado.";
        }
        catch (Exception ex)
        {
            LoginError.Text = ex.Message;
        }
        finally
        {
            SetLoginBusy(false);
            HideGuard();
            PassBox.Clear();
        }
    }

    void SetLoginBusy(bool busy, string? text = null)
    {
        loginBusy = busy;
        LoginButton.IsEnabled = !busy;
        UserBox.IsEnabled = PassBox.IsEnabled = !busy;
        LoginButton.Content = busy ? text ?? "Conectando…" : "Iniciar sesión";
        if (busy)
            LoginError.Text = "";
    }

    Task<string> AskGuardCode(string message) => Dispatcher.Invoke(() =>
    {
        guardTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        GuardMessage.Text = message;
        GuardCodeBox.Clear();
        CredentialsPanel.Visibility = Visibility.Collapsed;
        GuardPanel.Visibility = Visibility.Visible;
        GuardCodeBox.Focus();
        return guardTcs.Task;
    });

    void HideGuard()
    {
        GuardPanel.Visibility = Visibility.Collapsed;
        CredentialsPanel.Visibility = Visibility.Visible;
    }

    void OnGuardKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            OnGuardConfirmClick(sender, e);
    }

    void OnGuardConfirmClick(object sender, RoutedEventArgs e)
    {
        var code = GuardCodeBox.Text.Trim();
        if (code.Length == 0)
            return;
        GuardMessage.Text = "Verificando…";
        guardTcs?.TrySetResult(code);
    }

    void OnGuardCancelClick(object sender, RoutedEventArgs e) => guardTcs?.TrySetCanceled();

    // ================================================================ Cuenta

    void UpdateAccount()
    {
        var name = engine.PersonaName ?? engine.AccountName ?? "";
        AccountNameText.Text = name;
        AvatarLetter.Text = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "";
    }

    void OnLogoutClick(object sender, RoutedEventArgs e)
    {
        engine.Logout();
        rows.Clear();
        rowsById.Clear();
        ShowLogin();
    }

    // ================================================================ Privacidad

    async Task LoadPrivacyAsync()
    {
        SetPrivacyBusy(true);
        try
        {
            UpdatePrivacy(await engine.GetPrivacyAsync());
        }
        catch (Exception ex)
        {
            PrivacyStateText.Text = "?";
            PrivacyDot.Fill = (Brush)FindResource("StopBrush");
            PrivacyDescription.Text = "No se pudo leer la privacidad: " + ex.Message;
        }
        finally
        {
            SetPrivacyBusy(false);
        }
    }

    async void OnHideClick(object sender, RoutedEventArgs e) => await ChangePrivacyAsync(hide: true);

    async void OnShowClick(object sender, RoutedEventArgs e) => await ChangePrivacyAsync(hide: false);

    async Task ChangePrivacyAsync(bool hide)
    {
        if (privacyBusy)
            return;
        SetPrivacyBusy(true);
        PrivacyDescription.Text = "Cambiando…";
        try
        {
            UpdatePrivacy(await engine.SetGameDetailsHiddenAsync(hide));
            ShowNotice(hide ? "Listo: OCULTO." : "Listo: PÚBLICO.");
        }
        catch (Exception ex)
        {
            PrivacyDescription.Text = "No se pudo cambiar: " + ex.Message;
        }
        finally
        {
            SetPrivacyBusy(false);
        }
    }

    void SetPrivacyBusy(bool busy)
    {
        privacyBusy = busy;
        HideButton.IsEnabled = ShowButton.IsEnabled = !busy;
    }

    void UpdatePrivacy(PrivacyState state)
    {
        if (state.GameDetailsHidden)
        {
            PrivacyStateText.Text = "OCULTO";
            PrivacyDot.Fill = (Brush)FindResource("RedDotBrush");
            PrivacyDescription.Text = "Los demás te ven En línea, pero no qué juego estás ejecutando.";
        }
        else
        {
            PrivacyStateText.Text = "PÚBLICO";
            PrivacyDot.Fill = (Brush)FindResource("RunBrush");
            PrivacyDescription.Text = "Los demás ven a qué estás jugando y tus horas de juego.";
        }
    }

    // ================================================================ Juegos

    async Task LoadGamesAsync()
    {
        try
        {
            await engine.RefreshLibraryAsync();
        }
        catch (Exception ex)
        {
            GridEmptyText.Text = "No se pudo cargar la biblioteca: " + ex.Message;
            GridEmptyText.Visibility = Visibility.Visible;
        }
    }

    void SyncRows()
    {
        var games = engine.Games;
        var ids = new HashSet<uint>();
        foreach (var g in games)
        {
            ids.Add(g.AppId);
            if (rowsById.TryGetValue(g.AppId, out var row))
                row.Update(g);
            else
            {
                row = new GameRow(g);
                rowsById[g.AppId] = row;
                rows.Add(row);
            }
        }
        foreach (var stale in rows.Where(r => !ids.Contains(r.AppId)).ToList())
        {
            rows.Remove(stale);
            rowsById.Remove(stale.AppId);
        }

        view.Refresh();
        SyncRunning();

        if (rows.Count == 0 && engine.IsLoggedIn)
        {
            GridEmptyText.Text = "No se encontraron juegos en la cuenta.";
            GridEmptyText.Visibility = Visibility.Visible;
        }
        else
        {
            GridEmptyText.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    void SyncRunning()
    {
        var running = engine.Running.ToHashSet();
        foreach (var row in rows)
        {
            row.IsRunning = running.Contains(row.AppId);
            // En modo cromos el motor elige los juegos: las casillas siguen lo que esta en marcha.
            if (engine.CardsMode)
                row.IsChecked = row.IsRunning;
        }
        UpdateCounters();
    }

    void UpdateCounters()
    {
        var selected = rows.Count(r => r.IsChecked);
        var running = rows.Count(r => r.IsRunning);
        GamesCounter.Text = $"{selected} seleccionados · {running} en marcha";
        UpdateStatusBar();
    }

    bool FilterRow(object o)
    {
        var text = SearchBox.Text.Trim();
        return text.Length == 0
               || o is GameRow r && (r.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                                     || r.AppId.ToString() == text);
    }

    void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        view.Refresh();
    }

    void OnCheckAllClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in view.Cast<GameRow>())
            row.IsChecked = true;
        UpdateCounters();
    }

    void OnUncheckAllClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in rows)
            row.IsChecked = false;
        UpdateCounters();
    }

    void OnStartClick(object sender, RoutedEventArgs e)
    {
        // Se respeta el orden en que se ve la tabla, por si hay que recortar a 32.
        var ordered = view.Cast<GameRow>().Concat(rows).Where(r => r.IsChecked).Select(r => r.AppId).Distinct().ToList();
        if (ordered.Count == 0)
        {
            ShowNotice("Marcá al menos un juego.");
            return;
        }
        var started = engine.StartIdle(ordered);
        if (started < ordered.Count)
            ShowNotice($"Steam permite {SteamIdleEngine.MaxGames} juegos a la vez: se iniciaron los primeros {started}.");
        if (engine.PlayingBlocked)
            ShowNotice("Estás jugando en otro lado: el idle arranca cuando cierres ese juego.");
    }

    void OnStopClick(object sender, RoutedEventArgs e) => engine.StopIdle();

    void OnStartCardsClick(object sender, RoutedEventArgs e)
    {
        var started = engine.StartCardIdle();
        if (started == 0)
            ShowNotice("No hay juegos con cromos por soltar.");
        else
        {
            var total = engine.GamesWithCards().Count;
            if (total > started)
                ShowNotice($"Hay {total} juegos con cromos: se van rotando de a {started}.");
        }
    }

    void OnGridSorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        var dir = e.Column.SortDirection switch
        {
            ListSortDirection.Ascending => ListSortDirection.Descending,
            ListSortDirection.Descending => ListSortDirection.Ascending,
            // Primer clic: nombre A-Z; horas y cromos de mayor a menor.
            _ => e.Column.SortMemberPath == nameof(GameRow.Name) ? ListSortDirection.Ascending : ListSortDirection.Descending,
        };
        ApplySort(e.Column, dir);
    }

    void ApplySort(DataGridColumn column, ListSortDirection dir)
    {
        foreach (var c in GamesGrid.Columns)
            c.SortDirection = c == column ? dir : null;
        using (view.DeferRefresh())
        {
            view.SortDescriptions.Clear();
            view.SortDescriptions.Add(new SortDescription(column.SortMemberPath, dir));
            if (column.SortMemberPath != nameof(GameRow.Name))
                view.SortDescriptions.Add(new SortDescription(nameof(GameRow.Name), ListSortDirection.Ascending));
        }
    }

    /// <summary>Clic en cualquier parte de la fila marca/desmarca el juego.</summary>
    void OnGridClick(object sender, MouseButtonEventArgs e)
    {
        var node = e.OriginalSource as DependencyObject;
        while (node is not null and not DataGridRow)
        {
            if (node is CheckBox or DataGridColumnHeader or ScrollBar)
            {
                if (node is CheckBox)
                    Dispatcher.BeginInvoke(UpdateCounters, DispatcherPriority.Background);
                return;
            }
            node = node is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(node)
                : LogicalTreeHelper.GetParent(node);
        }
        if (node is DataGridRow { Item: GameRow row })
        {
            row.IsChecked = !row.IsChecked;
            UpdateCounters();
        }
    }

    // ================================================================ Barra de estado

    void UpdateStatusBar()
    {
        string text;
        string dot;
        switch (engine.State)
        {
            case ConnectionState.Online when engine.PlayingBlocked:
                text = "Estás jugando en otro lado: el idle está en pausa hasta que cierres ese juego";
                dot = "AmberBrush";
                break;
            case ConnectionState.Online:
                var running = engine.Running.Count;
                var cards = rows.Sum(r => r.Cards);
                text = $"Steam conectado · {running} {(running == 1 ? "juego sumando" : "juegos sumando")} horas · {cards} cromos por soltar";
                dot = "RunBrush";
                break;
            case ConnectionState.Connecting:
                text = "Conectando con Steam…";
                dot = "AmberBrush";
                break;
            case ConnectionState.Connected:
                text = "Conectado a Steam · falta iniciar sesión";
                dot = "AccentBrush";
                break;
            case ConnectionState.Reconnecting:
                text = "Se cortó la conexión. Reconectando…";
                dot = "AmberBrush";
                break;
            default:
                text = "Sin conexión a Steam";
                dot = "RedDotBrush";
                break;
        }
        StatusText.Text = text;
        StatusDot.Fill = (Brush)FindResource(dot);
    }

    void ShowNotice(string message)
    {
        NoticeText.Text = message;
        NoticeText.ToolTip = message;
        noticeTimer.Stop();
        noticeTimer.Start();
    }

    // ================================================================ Ventana

    void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
