using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MHE.Application.Modules.Verification;

public sealed class OtpSecurityOptions
{
    public const string SectionName = "Otp";
    public string Pepper { get; set; } = string.Empty;
}

public interface IOtpDisplayVault
{
    void StoreForUser(
        Guid factoryId,
        Guid bookingId,
        Guid? ownerProvisionedContextId,
        Guid otpId,
        string otpCode,
        DateTimeOffset expiresAtUtc);

    string? TryGetForUser(
        Guid factoryId,
        Guid bookingId,
        Guid otpId,
        Guid? callerProvisionedContextId,
        bool isAdmin,
        DateTimeOffset utcNow);

    void PurgeBookingOtps(Guid factoryId, Guid bookingId);
}

public interface IOtpCryptoService
{
    string GenerateSixDigitOtp();
    string GenerateSalt();
    string ComputeHash(Guid bookingId, string salt, string otpCode);
    bool VerifyHash(Guid bookingId, string salt, string candidateOtp, string storedHash);
}

public sealed class OtpCryptoService : IOtpCryptoService
{
    private readonly byte[] _hmacKey;

    public OtpCryptoService(OtpSecurityOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Pepper))
            throw new InvalidOperationException("OtpSecurityOptions.Pepper must be configured.");

        _hmacKey = SHA256.HashData(Encoding.UTF8.GetBytes($"mhe-otp-hmac-v1:{options.Pepper}"));
    }

    public string GenerateSixDigitOtp() =>
        RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    public string GenerateSalt() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public string ComputeHash(Guid bookingId, string salt, string otpCode)
    {
        if (string.IsNullOrWhiteSpace(salt))
            throw new ArgumentException("Salt is required.", nameof(salt));
        if (string.IsNullOrWhiteSpace(otpCode))
            throw new ArgumentException("OTP code is required.", nameof(otpCode));

        var payload = Encoding.UTF8.GetBytes($"{bookingId:N}:{salt}:{otpCode}");
        using var hmac = new HMACSHA256(_hmacKey);
        return Convert.ToHexString(hmac.ComputeHash(payload));
    }

    public bool VerifyHash(Guid bookingId, string salt, string candidateOtp, string storedHash)
    {
        if (string.IsNullOrWhiteSpace(salt) || string.IsNullOrWhiteSpace(candidateOtp) || string.IsNullOrWhiteSpace(storedHash))
            return false;

        try
        {
            var expectedHex = ComputeHash(bookingId, salt, candidateOtp);
            var expectedBytes = Convert.FromHexString(expectedHex);
            var storedBytes = Convert.FromHexString(storedHash);
            return expectedBytes.Length == storedBytes.Length
                && CryptographicOperations.FixedTimeEquals(expectedBytes, storedBytes);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
