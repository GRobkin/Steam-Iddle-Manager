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

namespace SteamIdle.App;

public partial class MainWindow : Window
{
    readonly SteamIdleEngine engine;
    readonly ObservableCollection<GameRow> rows = [];
    readonly Dictionary<uint, GameRow> rowsById = [];
    readonly ICollectionView view;
    readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(10) };

    // Textos puestos desde el codigo: se vuelven a calcular al cambiar de idioma.
    readonly Dictionary<FrameworkElement, Action> dynamicTexts = [];

    readonly TrayIcon tray;
    bool exitConfirmed;

    CancellationTokenSource? qrCts;
    TaskCompletionSource<string>? guardTcs;
    bool loginBusy;
    bool privacyBusy;
    bool refreshing;

    public MainWindow()
    {
        InitializeComponent();

        engine = new SteamIdleEngine(AppContext.BaseDirectory);
        engine.StateChanged += _ => Ui(UpdateStatusBar);
        engine.PlayingBlockedChanged += _ => Ui(UpdateStatusBar);
        engine.AccountChanged += () => Ui(UpdateAccount);
        engine.GamesChanged += () => Ui(SyncRows);
        engine.RunningChanged += () => Ui(SyncRunning);
        engine.Notice += notice => Ui(() => ShowEngineNotice(notice));
        engine.SessionExpired += () => Ui(() =>
        {
            ShowLogin();
            SetText(LoginError, () => Loc.T("Login_SessionExpired"));
        });

        GamesGrid.ItemsSource = rows;
        view = CollectionViewSource.GetDefaultView(rows);
        view.Filter = FilterRow;
        ApplySort(CardsColumn, ListSortDirection.Descending);

        BuildLanguageMenu();
        Loc.Instance.LanguageChanged += OnLanguageChanged;

        tray = new TrayIcon(open: RestoreFromTray, exit: ExitFromTray);

        noticeTimer.Tick += (_, _) => { NoticeText.Text = ""; noticeTimer.Stop(); };
        StateChanged += OnWindowStateChanged;
        Loaded += OnLoaded;
        Closing += OnWindowClosing;
        Closed += (_, _) =>
        {
            Loc.Instance.LanguageChanged -= OnLanguageChanged;
            tray.Dispose();
            engine.Dispose();
        };
    }

    void Ui(Action action) => Dispatcher.BeginInvoke(action);

    // ================================================================ Textos e idioma

    void SetText(TextBlock target, Func<string> text)
    {
        void Apply() => target.Text = text();
        dynamicTexts[target] = Apply;
        Apply();
    }

    void SetContent(ContentControl target, Func<string> text)
    {
        void Apply() => target.Content = text();
        dynamicTexts[target] = Apply;
        Apply();
    }

    void ClearText(TextBlock target)
    {
        dynamicTexts.Remove(target);
        target.Text = "";
    }

    void BuildLanguageMenu()
    {
        LanguageMenu.Items.Clear();
        foreach (var (code, name) in Loc.Languages)
        {
            var item = new MenuItem { Header = name, IsChecked = code == Loc.Instance.Language };
            item.Click += (_, _) =>
            {
                Loc.Instance.Language = code;
                AppSettings.SaveLanguage(code);
            };
            LanguageMenu.Items.Add(item);
        }
        LanguageButton.Content = "🌐  " + Loc.Instance.Language.ToUpperInvariant();
    }

    void OnLanguageClick(object sender, RoutedEventArgs e)
    {
        LanguageMenu.PlacementTarget = LanguageButton;
        LanguageMenu.Placement = PlacementMode.Bottom;
        LanguageMenu.IsOpen = true;
    }

    void OnLanguageChanged()
    {
        BuildLanguageMenu();
        tray.BuildMenu();
        foreach (var apply in dynamicTexts.Values.ToList())
            apply();
        foreach (var row in rows)
            row.RefreshTexts();
        UpdateCounters();
        NoticeText.Text = "";
    }

    // ================================================================ Inicio

    async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ShowLogin(startQr: false);
        SetLoginBusy(true);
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
            SetText(LoginError, () => Loc.F("Login_ResumeFailed", Loc.Describe(ex)));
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
        SellButton.Visibility = Visibility.Collapsed;
        sellWindow?.Close();
        HideGuard();
        PassBox.Clear();
        ClearText(LoginError);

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
        SellButton.Visibility = Visibility.Visible;

        ResizeMode = ResizeMode.CanResize;
        MinWidth = 760;
        MinHeight = 560;
        Width = 840;
        Height = 720;
        CenterOnScreen();

        UpdateAccount();
        UpdateStatusBar();
        SetText(GridEmptyText, () => Loc.T("Idle_Loading"));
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
                SetText(QrHint, () => Loc.T("Login_QrExpired"));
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
        SetText(QrHint, () => Loc.T("Login_QrHint"));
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
            SetText(LoginError, () => Loc.T("Login_MissingFields"));
            return;
        }

        SetLoginBusy(true);
        var authenticator = new SteamGuardAuthenticator(
            deviceCode: wrong => AskGuardCode(() => Loc.T(wrong ? "Guard_DeviceWrong" : "Guard_Device")),
            emailCode: (email, wrong) => AskGuardCode(() => wrong ? Loc.T("Guard_EmailWrong") : Loc.F("Guard_Email", email)));
        try
        {
            await engine.LoginWithCredentialsAsync(user, pass, authenticator);
            await EnterMainAsync();
        }
        catch (TaskCanceledException) when (guardTcs?.Task.IsCanceled == true)
        {
            SetText(LoginError, () => Loc.T("Login_Cancelled"));
        }
        catch (Exception ex)
        {
            SetText(LoginError, () => Loc.Describe(ex));
        }
        finally
        {
            SetLoginBusy(false);
            HideGuard();
            PassBox.Clear();
        }
    }

    void SetLoginBusy(bool busy)
    {
        loginBusy = busy;
        LoginButton.IsEnabled = !busy;
        UserBox.IsEnabled = PassBox.IsEnabled = !busy;
        SetContent(LoginButton, () => Loc.T(busy ? "Login_Connecting" : "Login_Button"));
        if (busy)
            ClearText(LoginError);
    }

    Task<string> AskGuardCode(Func<string> message) => Dispatcher.Invoke(() =>
    {
        guardTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        SetText(GuardMessage, message);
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
        SetText(GuardMessage, () => Loc.T("Guard_Verifying"));
        guardTcs?.TrySetResult(code);
    }

    void OnGuardCancelClick(object sender, RoutedEventArgs e) => guardTcs?.TrySetCanceled();

    // ================================================================ Cuenta

    void UpdateAccount()
    {
        var name = engine.PersonaName ?? engine.AccountName ?? "";
        AccountNameText.Text = name;
        AvatarLetter.Text = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "";
        ShowAvatar(engine.AvatarUrl);
    }

    string? shownAvatar;

    void ShowAvatar(string? url)
    {
        if (url == shownAvatar)
            return;
        shownAvatar = url;
        if (url is null)
        {
            AvatarImage.Visibility = Visibility.Collapsed;
            return;
        }

        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(url);
        image.DecodePixelWidth = 64;
        image.EndInit();
        // Se muestra recien cuando termino de bajar; si falla, queda la inicial.
        image.DownloadCompleted += (_, _) =>
        {
            if (shownAvatar == url)
                AvatarImage.Visibility = Visibility.Visible;
        };
        image.DownloadFailed += (_, _) => AvatarImage.Visibility = Visibility.Collapsed;
        AvatarImage.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        if (!image.IsDownloading)
            AvatarImage.Visibility = Visibility.Visible;
    }

    SellWindow? sellWindow;

    /// <summary>Abre la ventana de venta (una sola a la vez).</summary>
    void OnSellClick(object sender, RoutedEventArgs e)
    {
        if (sellWindow is not null)
        {
            sellWindow.Activate();
            return;
        }
        sellWindow = new SellWindow(engine) { Owner = this };
        sellWindow.Closed += (_, _) => sellWindow = null;
        sellWindow.Show();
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
        SetText(PrivacyDescription, () => Loc.T("Privacy_Loading"));
        try
        {
            UpdatePrivacy(await engine.GetPrivacyAsync());
        }
        catch (Exception ex)
        {
            PrivacyStateText.Text = "?";
            dynamicTexts.Remove(PrivacyStateText);
            PrivacyDot.Fill = (Brush)FindResource("StopBrush");
            SetText(PrivacyDescription, () => Loc.F("Privacy_ReadFailed", Loc.Describe(ex)));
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
        SetText(PrivacyDescription, () => Loc.T("Privacy_Changing"));
        try
        {
            UpdatePrivacy(await engine.SetGameDetailsHiddenAsync(hide));
            ShowNotice(Loc.T(hide ? "Privacy_DoneHidden" : "Privacy_DonePublic"));
        }
        catch (Exception ex)
        {
            SetText(PrivacyDescription, () => Loc.F("Privacy_ChangeFailed", Loc.Describe(ex)));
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
        var hidden = state.GameDetailsHidden;
        PrivacyDot.Fill = (Brush)FindResource(hidden ? "RedDotBrush" : "RunBrush");
        SetText(PrivacyStateText, () => Loc.T(hidden ? "Privacy_Hidden" : "Privacy_Public"));
        SetText(PrivacyDescription, () => Loc.T(hidden ? "Privacy_HiddenDesc" : "Privacy_PublicDesc"));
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
            SetText(GridEmptyText, () => Loc.F("Idle_LoadFailed", Loc.Describe(ex)));
            GridEmptyText.Visibility = Visibility.Visible;
        }
    }

    async void OnRefreshClick(object sender, RoutedEventArgs e)
    {
        if (refreshing)
            return;
        refreshing = true;
        RefreshButton.IsEnabled = false;
        try
        {
            await engine.RefreshLibraryAsync();
            ShowNotice(Loc.T("Idle_Refreshed"));
        }
        catch (Exception ex)
        {
            ShowNotice(Loc.F("Notice_RefreshFailed", Loc.Describe(ex)));
        }
        finally
        {
            refreshing = false;
            RefreshButton.IsEnabled = true;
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
            SetText(GridEmptyText, () => Loc.T("Idle_NoGames"));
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
        GamesCounter.Text = Loc.F("Idle_Counter", selected, running);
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
            ShowNotice(Loc.T("Idle_NoneChecked"));
            return;
        }
        var started = engine.StartIdle(ordered);
        if (started < ordered.Count)
            ShowNotice(Loc.F("Idle_Max", SteamIdleEngine.MaxGames, started));
        if (engine.PlayingBlocked)
            ShowNotice(Loc.T("Idle_Blocked"));
    }

    void OnStopClick(object sender, RoutedEventArgs e) => engine.StopIdle();

    void OnStartCardsClick(object sender, RoutedEventArgs e)
    {
        if (engine.StartCardIdle() == 0)
            ShowNotice(Loc.T("Idle_NoCards"));
        else if (engine.PlayingBlocked)
            ShowNotice(Loc.T("Idle_Blocked"));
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
                text = Loc.T("Status_Blocked");
                dot = "AmberBrush";
                break;
            case ConnectionState.Online:
                var running = engine.Running;
                var cards = rows.Sum(r => r.Cards);
                var activity = engine.CardsPhase switch
                {
                    CardsPhase.Drops when running.Count > 1 => Loc.F("Status_CardsMany", running.Count),
                    CardsPhase.Drops => Loc.F("Status_CardsDrops",
                        running.Select(id => rowsById.GetValueOrDefault(id)?.Name).FirstOrDefault(n => n is not null) ?? "?"),
                    CardsPhase.Hours => Loc.F("Status_CardsHours", running.Count, SteamIdleEngine.HoursUntilCardDrops),
                    _ => running.Count == 1 ? Loc.T("Status_OneGame") : Loc.F("Status_Games", running.Count),
                };
                text = Loc.F("Status_Online", activity, cards);
                dot = "RunBrush";
                break;
            case ConnectionState.Connecting:
                text = Loc.T("Status_Connecting");
                dot = "AmberBrush";
                break;
            case ConnectionState.Connected:
                text = Loc.T("Status_Connected");
                dot = "AccentBrush";
                break;
            case ConnectionState.Reconnecting:
                text = Loc.T("Status_Reconnecting");
                dot = "AmberBrush";
                break;
            default:
                text = Loc.T("Status_Disconnected");
                dot = "RedDotBrush";
                break;
        }
        StatusText.Text = text;
        StatusText.ToolTip = text;
        tray.SetStatus(text);
        StatusDot.Fill = (Brush)FindResource(dot);
    }

    void ShowEngineNotice(EngineNotice notice) => ShowNotice(notice.Kind switch
    {
        EngineNoticeKind.CardsReadFailed => Loc.F("Notice_CardsReadFailed", notice.Detail),
        EngineNoticeKind.LibraryRefreshFailed => Loc.F("Notice_RefreshFailed", notice.Detail),
        EngineNoticeKind.NoCardsLeft => Loc.T("Notice_NoCardsLeft"),
        EngineNoticeKind.CardsDropped => notice.Count == 1
            ? Loc.T("Notice_CardDropped")
            : Loc.F("Notice_CardsDropped", notice.Count),
        _ => notice.Kind.ToString(),
    });

    void ShowNotice(string message)
    {
        NoticeText.Text = message;
        NoticeText.ToolTip = message;
        noticeTimer.Stop();
        noticeTimer.Start();
    }

    // ================================================================ Ventana

    /// <summary>El boton – (o minimizar desde la barra de tareas) manda la ventana a la bandeja.</summary>
    void OnMinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    void OnWindowStateChanged(object? sender, EventArgs e)
    {
        RootBorder.BorderThickness = new Thickness(WindowState == WindowState.Maximized ? 7 : 1);
        if (WindowState == WindowState.Minimized)
            Hide(); // sigue corriendo: queda solo el icono al lado del reloj
    }

    void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>"Salir" del menu de la bandeja: cierra sin preguntar.</summary>
    void ExitFromTray()
    {
        exitConfirmed = true;
        Close();
    }

    /// <summary>La X cierra el programa, pero antes pide confirmacion.</summary>
    void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        // Sin ventana visible (por ejemplo, Windows apagandose) no se puede preguntar.
        if (exitConfirmed || !IsVisible)
            return;
        e.Cancel = true;
        if (ConfirmDialog.Ask(this, idling: engine.Running.Count > 0))
        {
            exitConfirmed = true;
            Dispatcher.BeginInvoke(Close);
        }
    }
}
