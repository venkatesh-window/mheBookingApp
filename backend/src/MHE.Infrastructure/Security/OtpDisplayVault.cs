using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using MHE.Application.Modules.Verification;

namespace MHE.Infrastructure.Security;

public sealed class OtpDisplayVault : IOtpDisplayVault
{
    private sealed record SealedOtpEntry(Guid OtpId, string NonceB64, string CipherB64, string TagB64);
    private sealed record VaultPayload(Guid OtpId, Guid? OwnerProvisionedContextId, string OtpCode, DateTimeOffset ExpiresAtUtc);

    private readonly IMemoryCache _cache;
    private readonly byte[] _aesKey;

    public OtpDisplayVault(IMemoryCache cache, OtpSecurityOptions options)
    {
        _cache = cache;
        if (string.IsNullOrWhiteSpace(options.Pepper))
            throw new InvalidOperationException("OtpSecurityOptions.Pepper must be configured.");

        _aesKey = SHA256.HashData(Encoding.UTF8.GetBytes($"mhe-otp-vault-aes-v1:{options.Pepper}"));
    }

    public void StoreForUser(
        Guid factoryId,
        Guid bookingId,
        Guid? ownerProvisionedContextId,
        Guid otpId,
        string otpCode,
        DateTimeOffset expiresAtUtc)
    {
        var payloadJson = JsonSerializer.SerializeToUtf8Bytes(new VaultPayload(otpId, ownerProvisionedContextId, otpCode, expiresAtUtc));
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[payloadJson.Length];
        var tag = new byte[16];
        var aad = Encoding.UTF8.GetBytes($"{factoryId:N}:{bookingId:N}");

        using (var aes = new AesGcm(_aesKey, tagSizeInBytes: 16))
        {
            aes.Encrypt(nonce, payloadJson, cipher, tag, aad);
        }

        var entry = new SealedOtpEntry(
            otpId,
            Convert.ToBase64String(nonce),
            Convert.ToBase64String(cipher),
            Convert.ToBase64String(tag));

        _cache.Set(BuildKey(factoryId, bookingId), entry, expiresAtUtc);
    }

    public string? TryGetForUser(
        Guid factoryId,
        Guid bookingId,
        Guid otpId,
        Guid? callerProvisionedContextId,
        bool isAdmin,
        DateTimeOffset utcNow)
    {
        if (!_cache.TryGetValue<SealedOtpEntry>(BuildKey(factoryId, bookingId), out var entry) || entry is null)
            return null;

        if (entry.OtpId != otpId)
            return null;

        try
        {
            var nonce = Convert.FromBase64String(entry.NonceB64);
            var cipher = Convert.FromBase64String(entry.CipherB64);
            var tag = Convert.FromBase64String(entry.TagB64);
            var plain = new byte[cipher.Length];
            var aad = Encoding.UTF8.GetBytes($"{factoryId:N}:{bookingId:N}");

            using (var aes = new AesGcm(_aesKey, tagSizeInBytes: 16))
            {
                aes.Decrypt(nonce, cipher, tag, plain, aad);
            }

            var payload = JsonSerializer.Deserialize<VaultPayload>(plain);
            if (payload is null || payload.OtpId != otpId || payload.ExpiresAtUtc <= utcNow)
                return null;

            if (!isAdmin && payload.OwnerProvisionedContextId.HasValue && payload.OwnerProvisionedContextId != callerProvisionedContextId)
                return null;

            return payload.OtpCode;
        }
        catch (CryptographicException)
        {
            return null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public void PurgeBookingOtps(Guid factoryId, Guid bookingId) =>
        _cache.Remove(BuildKey(factoryId, bookingId));

    private static string BuildKey(Guid factoryId, Guid bookingId) =>
        $"otp-vault:{factoryId:N}:{bookingId:N}";
}
