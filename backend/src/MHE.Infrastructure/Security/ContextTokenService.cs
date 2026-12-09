using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using MHE.Application.Common;
using MHE.Domain.Enums;

namespace MHE.Infrastructure.Security;

public sealed class ContextAuthOptions
{
    public const string SectionName = "ContextAuth";
    public string SigningKey { get; set; } = string.Empty;
    public string KeyId { get; set; } = "mhe-ctx-v1";
    public string AdminBootstrapKey { get; set; } = string.Empty;
    public int DefaultTokenHours { get; set; } = 720;
    public bool RequireAuthentication { get; set; } = true;
}

public sealed class CurrentFactoryContext : ICurrentFactoryContext
{
    public bool IsAuthenticated { get; private set; }
    public bool HasFactoryScope { get; private set; }
    public Guid FactoryId { get; private set; }
    public ContextType? ContextType { get; private set; }
    public AdminRole? AdminRole { get; private set; }
    public Guid? ProvisionedContextId { get; private set; }
    public Guid? DriverId { get; private set; }
    public string? DeviceOrStationCode { get; private set; }

    public void SetAuthorized(
        Guid factoryId,
        ContextType contextType,
        Guid? provisionedContextId,
        Guid? driverId,
        string deviceOrStationCode,
        AdminRole? adminRole = null)
    {
        IsAuthenticated = true;
        HasFactoryScope = true;
        FactoryId = factoryId;
        ContextType = contextType;
        AdminRole = contextType == Domain.Enums.ContextType.FactoryAdmin
            ? (adminRole ?? Domain.Enums.AdminRole.FactoryAdmin)
            : null;
        ProvisionedContextId = provisionedContextId.HasValue && provisionedContextId.Value != Guid.Empty
            ? provisionedContextId.Value
            : null;
        DriverId = driverId;
        DeviceOrStationCode = deviceOrStationCode;
    }

    public void SetBootstrapAdmin()
    {
        IsAuthenticated = true;
        HasFactoryScope = false;
        FactoryId = Guid.Empty;
        ContextType = Domain.Enums.ContextType.FactoryAdmin;
        AdminRole = Domain.Enums.AdminRole.SuperAdmin;
        ProvisionedContextId = null;
        DriverId = null;
        DeviceOrStationCode = "ADMIN_BOOTSTRAP";
    }

    public void Clear()
    {
        IsAuthenticated = false;
        HasFactoryScope = false;
        FactoryId = Guid.Empty;
        ContextType = null;
        AdminRole = null;
        ProvisionedContextId = null;
        DriverId = null;
        DeviceOrStationCode = null;
    }
}

public sealed class HmacContextTokenService : IContextTokenService
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);
    private readonly byte[] _keyBytes;

    public HmacContextTokenService(IOptions<ContextAuthOptions> options)
    {
        var key = options.Value.SigningKey;
        if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32)
        {
            if (options.Value.RequireAuthentication)
            {
                throw new InvalidOperationException(
                    "ContextAuth:SigningKey must be configured with at least 32 bytes. Do not hardcode production secrets in code.");
            }

            _keyBytes = RandomNumberGenerator.GetBytes(32);
            return;
        }

        _keyBytes = Encoding.UTF8.GetBytes(key);
    }

    public string IssueSignedToken(TokenPayload payload)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOpts);
        var payloadB64 = Base64UrlEncode(json);
        var sigBytes = ComputeHmac(payloadB64);
        var sigB64 = Base64UrlEncode(sigBytes);
        return $"{payloadB64}.{sigB64}";
    }

    public bool TryValidateSignature(string token, out TokenPayload? payload, out string failureReason)
    {
        payload = null;
        failureReason = string.Empty;

        if (string.IsNullOrWhiteSpace(token))
        {
            failureReason = "MISSING_TOKEN";
            return false;
        }

        var parts = token.Split('.');
        if (parts.Length != 2)
        {
            failureReason = "MALFORMED_TOKEN";
            return false;
        }

        byte[] suppliedSig;
        try
        {
            suppliedSig = Base64UrlDecode(parts[1]);
        }
        catch
        {
            failureReason = "MALFORMED_SIGNATURE";
            return false;
        }

        var expectedSig = ComputeHmac(parts[0]);
        if (!CryptographicOperations.FixedTimeEquals(expectedSig, suppliedSig))
        {
            failureReason = "INVALID_SIGNATURE";
            return false;
        }

        try
        {
            var payloadBytes = Base64UrlDecode(parts[0]);
            payload = JsonSerializer.Deserialize<TokenPayload>(payloadBytes, JsonOpts);
            if (payload is null || payload.FactoryId == Guid.Empty || payload.ProvisionedContextId == Guid.Empty)
            {
                failureReason = "INVALID_PAYLOAD";
                return false;
            }
            return true;
        }
        catch
        {
            failureReason = "INVALID_PAYLOAD";
            return false;
        }
    }

    public string ComputeTokenHash(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexString(bytes);
    }

    private byte[] ComputeHmac(string payloadB64)
    {
        using var hmac = new HMACSHA256(_keyBytes);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(payloadB64));
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string s)
    {
        var padded = s.Replace('-', '+').Replace('_', '/');
        padded = (padded.Length % 4) switch
        {
            2 => padded + "==",
            3 => padded + "=",
            _ => padded
        };
        return Convert.FromBase64String(padded);
    }
}
