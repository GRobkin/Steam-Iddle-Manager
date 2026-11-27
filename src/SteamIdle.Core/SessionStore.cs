using System.Security.Cryptography;
using System.Text.Json;

namespace SteamIdle.Core;

public sealed record SavedSession(string AccountName, ulong SteamId, string RefreshToken);

/// <summary>
/// Guarda la sesion (refresh token) en un archivo al lado del programa.
/// En Windows va cifrado con DPAPI: solo tu usuario de Windows en esta PC lo puede leer.
/// No compartir ni subir este archivo: da acceso a la cuenta.
/// </summary>
public sealed class SessionStore(string path)
{
    static readonly byte[] Entropy = "SteamIdleManager.v1"u8.ToArray();

    public string FilePath { get; } = path;

    public SavedSession? Load()
    {
        if (!File.Exists(FilePath))
            return null;
        try
        {
            var data = File.ReadAllBytes(FilePath);
            if (OperatingSystem.IsWindows())
                data = ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<SavedSession>(data);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or IOException)
        {
            // Archivo de otra PC/usuario o corrupto: no sirve, se descarta.
            Delete();
            return null;
        }
    }

    public void Save(SavedSession session)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(session);
        if (OperatingSystem.IsWindows())
            data = ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);

        var tmp = FilePath + ".tmp";
        File.WriteAllBytes(tmp, data);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, FilePath, overwrite: true);
    }

    public void Delete()
    {
        try { File.Delete(FilePath); }
        catch (IOException) { }
    }
}
