using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Data;
using System.Windows.Markup;
using SteamIdle.Core;
using SteamKit2;
using SteamKit2.Authentication;

namespace SteamIdle.App;

/// <summary>
/// Idioma actual de la interfaz. Cambiar <see cref="Language"/> actualiza en vivo
/// todos los textos enlazados con <c>{local:T Clave}</c>.
/// </summary>
public sealed class Loc : INotifyPropertyChanged
{
    public static Loc Instance { get; } = new();

    /// <summary>Codigo y nombre de cada idioma, en el orden del menu.</summary>
    public static readonly (string Code, string Name)[] Languages =
    [
        ("es", "Español"),
        ("en", "English"),
        ("pt", "Português"),
    ];

    string language = "es";

    public string Language
    {
        get => language;
        set
        {
            if (!Strings.Table.ContainsKey(value))
                return;
            language = value;

            var culture = CultureInfo.GetCultureInfo(value switch
            {
                "en" => "en-US",
                "pt" => "pt-BR",
                _ => "es-AR",
            });
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = culture;

            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
            LanguageChanged?.Invoke();
        }
    }

    public string this[string key] => Get(key);

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LanguageChanged;

    string Get(string key) =>
        Strings.Table[language].TryGetValue(key, out var s) ? s
        : Strings.Table["es"].TryGetValue(key, out var fallback) ? fallback
        : key;

    /// <summary>Texto traducido.</summary>
    public static string T(string key) => Instance.Get(key);

    /// <summary>Texto traducido con valores ({0}, {1}...).</summary>
    public static string F(string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(key), args);

    /// <summary>Idioma por defecto segun Windows: espanol, portugues o ingles.</summary>
    public static string SystemDefault() =>
        CultureInfo.InstalledUICulture.TwoLetterISOLanguageName switch
        {
            "es" => "es",
            "pt" => "pt",
            _ => "en",
        };

    /// <summary>Mensaje entendible para mostrar un error.</summary>
    public static string Describe(Exception ex) => ex switch
    {
        SteamLoginException l => LoginResult(l.Result),
        AuthenticationException a => LoginResult(a.Result),
        SteamIdleException { Error: SteamIdleError.PrivacyChangeRejected } s => F("Err_PrivacyChangeRejected", s.Detail),
        SteamIdleException s => T("Err_" + s.Error),
        SteamWebAuthException => T("Err_WebSession"),
        TimeoutException => T("Err_Timeout"),
        HttpRequestException h => F("Err_Network", h.Message),
        _ => ex.Message,
    };

    public static string LoginResult(EResult result) => result switch
    {
        EResult.InvalidPassword => T("Err_InvalidPassword"),
        EResult.AccessDenied or EResult.Expired or EResult.Revoked => T("Err_SessionExpired"),
        EResult.RateLimitExceeded or EResult.AccountLoginDeniedThrottle => T("Err_RateLimit"),
        EResult.InvalidLoginAuthCode or EResult.TwoFactorCodeMismatch => T("Err_GuardCode"),
        EResult.ServiceUnavailable or EResult.TryAnotherCM => T("Err_SteamDown"),
        _ => F("Err_LoginOther", result),
    };
}

/// <summary>Uso en XAML: <c>Text="{local:T Login_Title}"</c>.</summary>
public sealed class TExtension(string key) : MarkupExtension
{
    public string Key { get; set; } = key;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new Binding($"[{Key}]") { Source = Loc.Instance, Mode = BindingMode.OneWay }.ProvideValue(serviceProvider);
}

/// <summary>Preferencias guardadas en settings.json, al lado del .exe.</summary>
internal static class AppSettings
{
    static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "settings.json");

    sealed record Data(string? Language);

    public static string LoadLanguage()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(FilePath));
                if (data?.Language is { } lang && Strings.Table.ContainsKey(lang))
                    return lang;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        return Loc.SystemDefault();
    }

    public static void SaveLanguage(string language)
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(new Data(language)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
