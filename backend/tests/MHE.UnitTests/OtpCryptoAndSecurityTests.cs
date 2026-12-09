using Microsoft.Extensions.Caching.Memory;
using MHE.Application.Modules.Verification;
using MHE.Infrastructure.Security;

namespace MHE.UnitTests;

public sealed class OtpCryptoAndSecurityTests
{
    [Fact]
    public void GenerateSixDigitOtp_ProducesSixNumericDigits_WithHighVariance()
    {
        var svc = new OtpCryptoService(new OtpSecurityOptions { Pepper = "unit-test-otp-pepper-32-chars!!" });
        var generated = new HashSet<string>();

        for (var i = 0; i < 40; i++)
        {
            var otp = svc.GenerateSixDigitOtp();
            Assert.Equal(6, otp.Length);
            Assert.True(otp.All(char.IsAsciiDigit));
            generated.Add(otp);
        }

        Assert.True(generated.Count >= 35, "Expected CSPRNG 6-digit OTPs to avoid deterministic repetition.");
    }

    [Fact]
    public void ComputeHash_And_VerifyHash_UsePerRecordSaltAndBindingToBooking()
    {
        var svc = new OtpCryptoService(new OtpSecurityOptions { Pepper = "unit-test-otp-pepper-32-chars!!" });
        var bookingA = Guid.NewGuid();
        var bookingB = Guid.NewGuid();

        var salt1 = svc.GenerateSalt();
        var salt2 = svc.GenerateSalt();
        Assert.NotEqual(salt1, salt2);

        var hash1 = svc.ComputeHash(bookingA, salt1, "123456");
        var hash2 = svc.ComputeHash(bookingA, salt2, "123456");

        Assert.NotEqual(hash1, hash2);
        Assert.DoesNotContain("123456", hash1);
        Assert.True(svc.VerifyHash(bookingA, salt1, "123456", hash1));
        Assert.False(svc.VerifyHash(bookingA, salt1, "123457", hash1));
        Assert.False(svc.VerifyHash(bookingB, salt1, "123456", hash1));
        Assert.False(svc.VerifyHash(bookingA, salt2, "123456", hash1));
    }

    [Fact]
    public void OtpDisplayVault_RestrictsAccessByCreatorContext_AndPurgesImmediately()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var vault = new OtpDisplayVault(cache, new OtpSecurityOptions { Pepper = "unit-test-otp-pepper-32-chars!!" });

        var factoryId = Guid.NewGuid();
        var bookingId = Guid.NewGuid();
        var ownerCtx = Guid.NewGuid();
        var otherUserCtx = Guid.NewGuid();
        var otpId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        vault.StoreForUser(factoryId, bookingId, ownerCtx, otpId, "987654", now.AddMinutes(5));

        Assert.Equal("987654", vault.TryGetForUser(factoryId, bookingId, otpId, ownerCtx, isAdmin: false, now));
        Assert.Null(vault.TryGetForUser(factoryId, bookingId, otpId, otherUserCtx, isAdmin: false, now));
        Assert.Equal("987654", vault.TryGetForUser(factoryId, bookingId, otpId, otherUserCtx, isAdmin: true, now));
        Assert.Null(vault.TryGetForUser(factoryId, bookingId, otpId, ownerCtx, isAdmin: false, now.AddMinutes(6)));

        vault.PurgeBookingOtps(factoryId, bookingId);
        Assert.Null(vault.TryGetForUser(factoryId, bookingId, otpId, ownerCtx, isAdmin: true, now));
    }
}
