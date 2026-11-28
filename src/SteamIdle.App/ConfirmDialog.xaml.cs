using System.Windows;

namespace SteamIdle.App;

/// <summary>Confirmacion al cerrar el programa con la X.</summary>
public partial class ConfirmDialog : Window
{
    public ConfirmDialog(bool idling)
    {
        InitializeComponent();
        BodyText.Text = Loc.T(idling ? "Exit_BodyIdling" : "Exit_Body");
        Loaded += (_, _) => CancelButton.Focus();
    }

    /// <summary>Muestra la confirmacion. Devuelve true si el usuario eligio cerrar.</summary>
    public static bool Ask(Window owner, bool idling) =>
        new ConfirmDialog(idling) { Owner = owner }.ShowDialog() == true;

    void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;

    void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
