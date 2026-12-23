using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace CanDoItAll.Web.Api;

internal static class InferenceFingerprint {
    private static IDataProtector Protector(HttpContext context) =>
        context.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("CanDoItAll.InferenceAdmission.v1");

    private static byte[] Digest<T>(T payload) => SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload));

    public static string Protect<T>(HttpContext context, T payload) =>
        Convert.ToBase64String(Protector(context).Protect(Digest(payload)));

    public static bool Matches<T>(HttpContext context, T payload, string fingerprint) {
        try {
            var expected = Protector(context).Unprotect(Convert.FromBase64String(fingerprint));
            return CryptographicOperations.FixedTimeEquals(expected, Digest(payload));
        } catch (Exception error) when (error is CryptographicException or FormatException) {
            return false;
        }
    }
}
