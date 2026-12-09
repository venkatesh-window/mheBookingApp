using Microsoft.Extensions.Options;
using MHE.Application.Common;
using MHE.Domain.Enums;
using MHE.Infrastructure.Security;

namespace MHE.UnitTests;

public sealed class ContextTokenServiceTests
{
    private static HmacContextTokenService CreateService(string key = "unit-test-signing-key-with-at-least-32-characters!!") =>
        new(Options.Create(new ContextAuthOptions { SigningKey = key, KeyId = "test-v1" }));

    [Fact]
    public void IssueAndValidate_ValidToken_ReturnsOriginalPayload()
    {
        var svc = CreateService();
        var payload = new TokenPayload(
            Guid.NewGuid(),
            Guid.NewGuid(),
            ContextType.DriverPortal,
            Guid.NewGuid(),
            "TAB-01",
            "test-v1",
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow.AddHours(2));

        var token = svc.IssueSignedToken(payload);
        var ok = svc.TryValidateSignature(token, out var decoded, out var reason);

        Assert.True(ok);
        Assert.Equal(string.Empty, reason);
        Assert.NotNull(decoded);
        Assert.Equal(payload.FactoryId, decoded!.FactoryId);
        Assert.Equal(payload.DriverId, decoded.DriverId);
        Assert.Equal(payload.ContextType, decoded.ContextType);
    }

    [Fact]
    public void TryValidateSignature_TamperedPayload_Fails()
    {
        var svc = CreateService();
        var payload = new TokenPayload(
            Guid.NewGuid(),
            Guid.NewGuid(),
            ContextType.UserPortal,
            null,
            "KIOSK-01",
            "test-v1",
            DateTimeOffset.UtcNow,
            null);

        var token = svc.IssueSignedToken(payload);
        var parts = token.Split('.');
        var tampered = $"{parts[0]}A.{parts[1]}";

        var ok = svc.TryValidateSignature(tampered, out _, out var reason);
        Assert.False(ok);
        Assert.Equal("INVALID_SIGNATURE", reason);
    }

    [Fact]
    public void TryValidateSignature_DifferentSigningKey_Fails()
    {
        var issuer = CreateService("first-signing-key-with-more-than-32-characters!!");
        var verifier = CreateService("other-signing-key-with-more-than-32-characters!!");
        var payload = new TokenPayload(Guid.NewGuid(), Guid.NewGuid(), ContextType.UserPortal, null, "K1", "k1", DateTimeOffset.UtcNow, null);

        var token = issuer.IssueSignedToken(payload);
        Assert.False(verifier.TryValidateSignature(token, out _, out _));
    }
}
