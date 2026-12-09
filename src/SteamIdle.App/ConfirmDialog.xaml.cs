using System.Windows;

namespace SteamIdle.App;

/// <summary>Confirmacion con dos botones (cerrar el programa, vender, etc.).</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(string title, string body, string hint, string confirm, bool danger)
    {
        InitializeComponent();
        TitleText.Text = title;
        BodyText.Text = body;
        HintText.Text = hint;
        ConfirmButton.Content = confirm;
        if (!danger)
            ConfirmButton.Style = (Style)FindResource("BtnGreen");
        Loaded += (_, _) => CancelButton.Focus();
    }

    /// <summary>Confirmacion al cerrar con la X. Devuelve true si el usuario eligio cerrar.</summary>
    public static bool Ask(Window owner, bool idling) =>
        Ask(owner, Loc.T("Exit_Title"), Loc.T(idling ? "Exit_BodyIdling" : "Exit_Body"),
            Loc.T("Exit_Hint"), Loc.T("Exit_Confirm"), danger: true);

    /// <summary>Muestra la confirmacion. Devuelve true si el usuario confirmo.</summary>
    public static bool Ask(Window owner, string title, string body, string hint, string confirm, bool danger) =>
        new ConfirmDialog(title, body, hint, confirm, danger) { Owner = owner }.ShowDialog() == true;

    void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;

    void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
