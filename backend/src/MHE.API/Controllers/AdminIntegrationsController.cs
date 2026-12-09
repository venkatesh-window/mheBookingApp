using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using MHE.Application.Modules.Integrations;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin/integrations")]
public sealed class AdminIntegrationsController : ControllerBase
{
    private readonly EnterpriseSyncOrchestrator _orchestrator;
    private readonly IEnterpriseIdentityService _identityService;
    private readonly IHostEnvironment _env;

    public AdminIntegrationsController(
        EnterpriseSyncOrchestrator orchestrator,
        IEnterpriseIdentityService identityService,
        IHostEnvironment env)
    {
        _orchestrator = orchestrator;
        _identityService = identityService;
        _env = env;
    }

    [HttpGet("overview")]
    public async Task<ActionResult<EnterpriseIntegrationsOverviewDto>> GetOverview(
        [FromQuery] Guid? factoryId,
        CancellationToken ct) =>
        Ok(await _orchestrator.GetOverviewAsync(factoryId, _env.EnvironmentName, _identityService.GetStatus(), ct));

    [HttpPost("{domain}/sync")]
    public async Task<ActionResult<IntegrationSyncRunDto>> TriggerSync(
        string domain,
        [FromQuery] Guid? factoryId,
        [FromBody] TriggerIntegrationSyncRequestDto? request,
        CancellationToken ct) =>
        Ok(await _orchestrator.RunSyncAsync(
            factoryId,
            domain,
            request ?? new TriggerIntegrationSyncRequestDto("INCREMENTAL", null),
            ct));

    [HttpGet("runs")]
    public async Task<ActionResult<IReadOnlyList<IntegrationSyncRunDto>>> ListRuns(
        [FromQuery] Guid? factoryId,
        [FromQuery] string? domain,
        [FromQuery] int take = 30,
        CancellationToken ct = default) =>
        Ok(await _orchestrator.ListSyncRunsAsync(factoryId, domain, take, ct));

    [HttpGet("dead-letters")]
    public async Task<ActionResult<IReadOnlyList<IntegrationDeadLetterDto>>> ListDeadLetters(
        [FromQuery] Guid? factoryId,
        [FromQuery] string? status,
        [FromQuery] int take = 50,
        CancellationToken ct = default) =>
        Ok(await _orchestrator.ListDeadLettersAsync(factoryId, status, take, ct));

    [HttpPost("dead-letters/{deadLetterId:guid}/retry")]
    public async Task<ActionResult<IntegrationDeadLetterDto>> RetryDeadLetter(
        Guid deadLetterId,
        [FromQuery] Guid? factoryId,
        CancellationToken ct) =>
        Ok(await _orchestrator.RetryDeadLetterAsync(factoryId, deadLetterId, ct));

    [HttpGet("notifications")]
    public async Task<ActionResult<IReadOnlyList<NotificationDeliveryLogDto>>> ListNotifications(
        [FromQuery] Guid? factoryId,
        [FromQuery] int take = 50,
        CancellationToken ct = default) =>
        Ok(await _orchestrator.ListNotificationLogsAsync(factoryId, take, ct));

    [HttpGet("identity-mappings")]
    public async Task<ActionResult<IReadOnlyList<ExternalIdentityMappingDto>>> ListIdentityMappings(
        [FromQuery] Guid? factoryId,
        [FromQuery] int take = 50,
        CancellationToken ct = default) =>
        Ok(await _orchestrator.ListIdentityMappingsAsync(factoryId, take, ct));

    [HttpPost("identity/preview-mapping")]
    public async Task<ActionResult<ClaimMappingPreviewResultDto>> PreviewMapping(
        [FromBody] ClaimMappingPreviewRequestDto request,
        CancellationToken ct) =>
        Ok(await _identityService.PreviewClaimMappingAsync(request, ct));
}
