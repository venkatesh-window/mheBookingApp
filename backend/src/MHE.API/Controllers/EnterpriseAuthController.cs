using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using MHE.Application.Common;
using MHE.Application.Modules.Integrations;
using MHE.Domain.Common;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/auth/enterprise")]
public sealed class EnterpriseAuthController : ControllerBase
{
    private readonly IEnterpriseIdentityService _identityService;
    private readonly ICurrentFactoryContext _context;

    public EnterpriseAuthController(
        IEnterpriseIdentityService identityService,
        ICurrentFactoryContext context)
    {
        _identityService = identityService;
        _context = context;
    }

    [HttpGet("status")]
    public ActionResult<EnterpriseAuthStatusDto> GetStatus() =>
        Ok(_identityService.GetStatus());

    [HttpPost("exchange")]
    public async Task<ActionResult<EnterpriseTokenExchangeResponseDto>> ExchangeToken(
        [FromBody] EnterpriseTokenExchangeRequestDto request,
        CancellationToken ct)
    {
        var rawToken = request.AccessOrIdToken;
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            var auth = Request.Headers.Authorization.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(auth) && auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                rawToken = auth["Bearer ".Length..].Trim();
            }
        }

        if (string.IsNullOrWhiteSpace(rawToken))
            throw new AppDomainException("MISSING_ENTERPRISE_TOKEN", "Supply an OIDC access/ID JWT in body or Authorization Bearer header.", 401);

        var res = await _identityService.ExchangeExternalTokenAsync(rawToken, request.DeviceOrStationCode, ct);
        return Ok(res);
    }

    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        if (_context.ProvisionedContextId is not Guid ctxId || ctxId == Guid.Empty)
        {
            return Ok(new { revoked = false, reason = "No provisioned session token attached." });
        }

        await _identityService.RevokeEnterpriseSessionAsync(ctxId, ct);
        return Ok(new { revoked = true, provisionedContextId = ctxId });
    }
}
