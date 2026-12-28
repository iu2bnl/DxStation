using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DxStation.Core.Platform;

/// <summary>
/// Cifratura di password e chiavi. Windows: DPAPI. macOS: AES-GCM con una chiave tenuta nel Portachiavi.
/// Altrove (solo sviluppo e test): chiave in un file leggibile dal solo utente.
/// </summary>
public static class Secrets
{
    private static byte[]? _key;
    private static readonly object Sync = new();

    public static byte[] Protect(byte[] data)
    {
        if (OperatingSystem.IsWindows()) return ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
        var nonce = RandomNumberGenerator.GetBytes(12); var tag = new byte[16]; var enc = new byte[data.Length];
        using var aes = new AesGcm(Key(), 16);
        aes.Encrypt(nonce, data, enc, tag);
        return [.. nonce, .. tag, .. enc];
    }

    public static byte[] Unprotect(byte[] data)
    {
        if (OperatingSystem.IsWindows()) return ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
        if (data.Length < 28) throw new CryptographicException("dati non validi");
        var plain = new byte[data.Length - 28];
        using var aes = new AesGcm(Key(), 16);
        aes.Decrypt(data.AsSpan(0, 12), data.AsSpan(28), data.AsSpan(12, 16), plain);
        return plain;
    }

    private static byte[] Key()
    {
        lock (Sync) return _key ??= OperatingSystem.IsMacOS() ? KeychainKey() : FileKey();
    }

    private static byte[] FileKey()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dxstation-dev.key");
        if (!File.Exists(path))
        {
            File.WriteAllBytes(path, RandomNumberGenerator.GetBytes(32));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        return File.ReadAllBytes(path);
    }

    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private const int NotFound = -25300;
    [DllImport(Security)] private static extern int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account, out uint length, out IntPtr data, IntPtr item);
    [DllImport(Security)] private static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account, uint length, byte[] data, IntPtr item);
    [DllImport(Security)] private static extern int SecKeychainItemFreeContent(IntPtr attributes, IntPtr data);

    private static byte[] KeychainKey()
    {
        byte[] s = Encoding.UTF8.GetBytes("DxStation"), a = Encoding.UTF8.GetBytes("chiave delle password");
        int r = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, out var length, out var data, IntPtr.Zero);
        if (r == 0)
        {
            var key = new byte[length]; Marshal.Copy(data, key, 0, (int)length); SecKeychainItemFreeContent(IntPtr.Zero, data);
            return key;
        }
        // se l'accesso è negato non si crea una chiave nuova: le password salvate diventerebbero illeggibili
        if (r != NotFound) throw new CryptographicException($"Il Portachiavi non dà accesso alla chiave (errore {r})");
        var fresh = RandomNumberGenerator.GetBytes(32);
        r = SecKeychainAddGenericPassword(IntPtr.Zero, (uint)s.Length, s, (uint)a.Length, a, (uint)fresh.Length, fresh, IntPtr.Zero);
        if (r != 0) throw new CryptographicException($"Non riesco a salvare la chiave nel Portachiavi (errore {r})");
        return fresh;
    }
}
