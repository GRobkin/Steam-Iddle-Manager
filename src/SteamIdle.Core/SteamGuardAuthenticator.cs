using SteamKit2.Authentication;

namespace SteamIdle.Core;

/// <summary>
/// Pide los codigos de Steam Guard a quien use el motor (la ventana, o la consola en modo headless).
/// </summary>
/// <param name="deviceCode">Pide el codigo de la app del celular. El bool indica si el anterior estaba mal.</param>
/// <param name="emailCode">Pide el codigo que llego al correo indicado.</param>
public sealed class SteamGuardAuthenticator(
    Func<bool, Task<string>> deviceCode,
    Func<string, bool, Task<string>> emailCode) : IAuthenticator
{
    public Task<string> GetDeviceCodeAsync(bool previousCodeWasIncorrect) =>
        deviceCode(previousCodeWasIncorrect);

    public Task<string> GetEmailCodeAsync(string email, bool previousCodeWasIncorrect) =>
        emailCode(email, previousCodeWasIncorrect);

    // false = en vez de esperar la confirmacion en la app, pedir el codigo.
    // Asi funciona igual con codigo de la app o del correo.
    public Task<bool> AcceptDeviceConfirmationAsync() => Task.FromResult(false);
}
