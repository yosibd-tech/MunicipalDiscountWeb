using System.Security.Cryptography;
using System.Text;

namespace MunicipalDiscountWeb.Classes;

/// <summary>
/// Wraps Windows DPAPI for encrypting / decrypting small secrets such as
/// the SQL Server SA password. Uses LocalMachine scope, so the encrypted
/// value works for any user on the encrypting machine, but is unusable
/// on any other machine.
///
/// This is a deliberate copy of the desktop app's SecretProtector so the
/// same EncryptedPassword value in appsettings.json works for both. The
/// Entropy value MUST stay identical to the desktop one or existing
/// encrypted passwords stop decrypting.
/// </summary>
public static class SecretProtector
{
    private static readonly byte[] Entropy =
        Encoding.UTF8.GetBytes("MunicipalDiscount-v1");

    public static string Encrypt(string plainText)
    {
        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText);
        byte[] cipherBytes = ProtectedData.Protect(
            plainBytes, Entropy, DataProtectionScope.LocalMachine);
        return Convert.ToBase64String(cipherBytes);
    }

    public static string Decrypt(string base64CipherText)
    {
        byte[] cipherBytes = Convert.FromBase64String(base64CipherText);
        byte[] plainBytes = ProtectedData.Unprotect(
            cipherBytes, Entropy, DataProtectionScope.LocalMachine);
        return Encoding.UTF8.GetString(plainBytes);
    }
}
