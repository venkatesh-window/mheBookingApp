using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using MHE.Application.DTOs;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Analytics;
using MHE.Application.Modules.Validation;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/admin")]
public sealed class AdminOperationsController : ControllerBase
{
    private readonly AdminDashboardService _dashboard;
    private readonly OperationalAlertService _alerts;
    private readonly AdminReportsService _reports;
    private readonly OperationalIntelligenceService _intelligence;
    private readonly AdminCrudService _crud;
    private readonly FactoryDatasetValidationService _validation;
    private readonly PilotFeedbackService _feedback;
    private readonly IConfiguration _config;
    private readonly IHostEnvironment _env;

    public AdminOperationsController(
        AdminDashboardService dashboard,
        OperationalAlertService alerts,
        AdminReportsService reports,
        OperationalIntelligenceService intelligence,
        AdminCrudService crud,
        FactoryDatasetValidationService validation,
        PilotFeedbackService feedback,
        IConfiguration config,
        IHostEnvironment env)
    {
        _dashboard = dashboard;
        _alerts = alerts;
        _reports = reports;
        _intelligence = intelligence;
        _crud = crud;
        _validation = validation;
        _feedback = feedback;
        _config = config;
        _env = env;
    }

    [HttpGet("dashboard")]
    public async Task<ActionResult<AdminDashboardSummaryDto>> GetDashboard([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _dashboard.GetDashboardAsync(factoryId, ct));

    [HttpGet("operations/live")]
    public async Task<ActionResult<LiveOperationsMapDto>> GetLiveOperations([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _dashboard.GetLiveOperationsMapAsync(factoryId, ct));

    [HttpGet("alerts")]
    public async Task<ActionResult<IReadOnlyList<OperationalAlertDto>>> ListAlerts(
        [FromQuery] Guid? factoryId,
        [FromQuery] string? status,
        [FromQuery] string? severity,
        [FromQuery] string? alertType,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        Ok(await _alerts.ListAlertsAsync(factoryId, status, severity, alertType, page, pageSize, ct));

    [HttpPost("alerts/{alertId:guid}/acknowledge")]
    public async Task<ActionResult<OperationalAlertDto>> AcknowledgeAlert(
        Guid alertId,
        [FromQuery] Guid? factoryId,
        [FromBody] AlertOperatorActionRequestDto? request,
        CancellationToken ct) =>
        Ok(await _alerts.AcknowledgeAsync(alertId, factoryId, request, ct));

    [HttpPost("alerts/{alertId:guid}/assign")]
    public async Task<ActionResult<OperationalAlertDto>> AssignAlert(
        Guid alertId,
        [FromQuery] Guid? factoryId,
        [FromBody] AlertOperatorActionRequestDto request,
        CancellationToken ct) =>
        Ok(await _alerts.AssignAsync(alertId, factoryId, request, ct));

    [HttpPost("alerts/{alertId:guid}/resolve")]
    public async Task<ActionResult<OperationalAlertDto>> ResolveAlert(
        Guid alertId,
        [FromQuery] Guid? factoryId,
        [FromBody] AlertOperatorActionRequestDto? request,
        CancellationToken ct) =>
        Ok(await _alerts.ResolveAsync(alertId, factoryId, request, ct));

    [HttpGet("reports/analytics")]
    public async Task<ActionResult<AnalyticsReportDto>> GetAnalytics(
        [FromQuery] Guid? factoryId,
        [FromQuery] DateTimeOffset? fromUtc,
        [FromQuery] DateTimeOffset? toUtc,
        CancellationToken ct) =>
        Ok(await _reports.GetAnalyticsAsync(factoryId, fromUtc, toUtc, ct));

    [HttpGet("reports/export.csv")]
    public async Task<IActionResult> ExportAnalyticsCsv(
        [FromQuery] Guid? factoryId,
        [FromQuery] DateTimeOffset? fromUtc,
        [FromQuery] DateTimeOffset? toUtc,
        CancellationToken ct)
    {
        var (fileName, csv) = await _reports.ExportCsvAsync(factoryId, fromUtc, toUtc, ct);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", fileName);
    }

    [HttpGet("analytics/intelligence")]
    public async Task<ActionResult<OperationalIntelligenceReportDto>> GetOperationalIntelligence(
        [FromQuery] Guid? factoryId,
        [FromQuery] DateTimeOffset? fromUtc,
        [FromQuery] DateTimeOffset? toUtc,
        [FromQuery] Guid? mheTypeId,
        CancellationToken ct) =>
        Ok(await _intelligence.GetIntelligenceReportAsync(factoryId, fromUtc, toUtc, mheTypeId, ct));

    [HttpGet("analytics/forecast")]
    public async Task<ActionResult<DemandForecastReportDto>> GetDemandForecast(
        [FromQuery] Guid? factoryId,
        [FromQuery] int historyDays = 30,
        [FromQuery] int horizonHours = 24,
        CancellationToken ct = default) =>
        Ok(await _intelligence.GetDemandForecastAsync(factoryId, historyDays, horizonHours, ct));

    [HttpPost("analytics/dispatch-advisories/apply")]
    public async Task<ActionResult<FactoryDispatchConfigDto>> ApplyDispatchAdvisory(
        [FromQuery] Guid? factoryId,
        [FromBody] ApplyDispatchAdvisoryRequestDto request,
        CancellationToken ct) =>
        Ok(await _intelligence.ApplyDispatchAdvisoryAsync(factoryId, request, ct));

    [HttpGet("audit-logs")]
    public async Task<ActionResult<IReadOnlyList<AuditLogEntryDto>>> GetAuditLogs(
        [FromQuery] Guid? factoryId,
        [FromQuery] string? action,
        [FromQuery] string? actorType,
        [FromQuery] string? entityType,
        [FromQuery] string? outcome,
        [FromQuery] DateTimeOffset? fromUtc,
        [FromQuery] DateTimeOffset? toUtc,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        Ok(await _dashboard.GetAuditLogsAsync(factoryId, action, actorType, entityType, outcome, fromUtc, toUtc, page, pageSize, ct));

    [HttpGet("system/health-metrics")]
    public async Task<ActionResult<SystemHealthMetricsDto>> GetSystemHealthMetrics(CancellationToken ct) =>
        Ok(await _dashboard.GetSystemHealthMetricsAsync(_config.GetValue<bool>("Redis:Enabled"), _env.EnvironmentName, ct));

    [HttpGet("factories")]
    public async Task<ActionResult<IReadOnlyList<AdminFactoryDto>>> ListFactories([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _crud.ListFactoriesAsync(factoryId, ct));

    [HttpPost("factories")]
    public async Task<ActionResult<AdminFactoryDto>> CreateFactory([FromBody] CreateFactoryRequestDto request, CancellationToken ct) =>
        Created(string.Empty, await _crud.CreateFactoryAsync(request, ct));

    [HttpPut("factories/{factoryId:guid}")]
    public async Task<ActionResult<AdminFactoryDto>> UpdateFactory(Guid factoryId, [FromBody] UpdateFactoryRequestDto request, CancellationToken ct) =>
        Ok(await _crud.UpdateFactoryAsync(factoryId, request, ct));

    [HttpGet("mhe/types")]
    public async Task<ActionResult<IReadOnlyList<AdminMheTypeDto>>> ListMheTypes([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _crud.ListMheTypesAsync(factoryId, ct));

    [HttpPost("mhe/types")]
    public async Task<ActionResult<AdminMheTypeDto>> CreateMheType([FromQuery] Guid? factoryId, [FromBody] UpsertMheTypeRequestDto request, CancellationToken ct) =>
        Created(string.Empty, await _crud.CreateMheTypeAsync(factoryId, request, ct));

    [HttpPut("mhe/types/{mheTypeId:guid}")]
    public async Task<ActionResult<AdminMheTypeDto>> UpdateMheType(Guid mheTypeId, [FromQuery] Guid? factoryId, [FromBody] UpsertMheTypeRequestDto request, CancellationToken ct) =>
        Ok(await _crud.UpdateMheTypeAsync(factoryId, mheTypeId, request, ct));

    [HttpGet("mhe/assets")]
    public async Task<ActionResult<IReadOnlyList<AdminMheAssetDto>>> ListMheAssets([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _crud.ListMheAssetsAsync(factoryId, ct));

    [HttpPost("mhe/assets")]
    public async Task<ActionResult<AdminMheAssetDto>> CreateMheAsset([FromQuery] Guid? factoryId, [FromBody] UpsertMheAssetRequestDto request, CancellationToken ct) =>
        Created(string.Empty, await _crud.CreateMheAssetAsync(factoryId, request, ct));

    [HttpPatch("mhe/assets/{assetId:guid}/status")]
    public async Task<ActionResult<AdminMheAssetDto>> UpdateMheAssetStatus(Guid assetId, [FromQuery] Guid? factoryId, [FromBody] UpdateMheStatusRequestDto request, CancellationToken ct) =>
        Ok(await _crud.UpdateMheAssetStatusAsync(factoryId, assetId, request, ct));

    [HttpGet("drivers")]
    public async Task<ActionResult<IReadOnlyList<AdminDriverDto>>> ListDrivers([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _crud.ListDriversAsync(factoryId, ct));

    [HttpPost("drivers")]
    public async Task<ActionResult<AdminDriverDto>> CreateDriver([FromQuery] Guid? factoryId, [FromBody] UpsertDriverRequestDto request, CancellationToken ct) =>
        Created(string.Empty, await _crud.CreateDriverAsync(factoryId, request, ct));

    [HttpPut("drivers/{driverId:guid}")]
    public async Task<ActionResult<AdminDriverDto>> UpdateDriver(Guid driverId, [FromQuery] Guid? factoryId, [FromBody] UpsertDriverRequestDto request, CancellationToken ct) =>
        Ok(await _crud.UpdateDriverAsync(factoryId, driverId, request, ct));

    [HttpPost("drivers/{driverId:guid}/qualifications")]
    public async Task<ActionResult<AdminDriverDto>> AddDriverQualification(Guid driverId, [FromQuery] Guid? factoryId, [FromBody] AddDriverQualificationRequestDto request, CancellationToken ct) =>
        Ok(await _crud.AddDriverQualificationAsync(factoryId, driverId, request, ct));

    [HttpGet("locations")]
    public async Task<ActionResult<IReadOnlyList<FactoryLocationDto>>> ListLocations([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _crud.ListLocationsAsync(factoryId, ct));

    [HttpPost("locations")]
    public async Task<ActionResult<FactoryLocationDto>> CreateLocation([FromQuery] Guid? factoryId, [FromBody] UpsertFactoryLocationRequestDto request, CancellationToken ct) =>
        Created(string.Empty, await _crud.CreateLocationAsync(factoryId, request, ct));

    [HttpPut("locations/{locationId:guid}")]
    public async Task<ActionResult<FactoryLocationDto>> UpdateLocation(Guid locationId, [FromQuery] Guid? factoryId, [FromBody] UpsertFactoryLocationRequestDto request, CancellationToken ct) =>
        Ok(await _crud.UpdateLocationAsync(factoryId, locationId, request, ct));

    [HttpGet("road-network")]
    public async Task<IActionResult> GetRoadNetwork([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _crud.GetRoadNetworkAsync(factoryId, ct));

    [HttpPost("road-nodes")]
    public async Task<ActionResult<LiveOperationsRoadNodeDto>> CreateRoadNode([FromQuery] Guid? factoryId, [FromBody] UpsertRoadNodeRequestDto request, CancellationToken ct) =>
        Created(string.Empty, await _crud.CreateRoadNodeAsync(factoryId, request, ct));

    [HttpPost("road-edges")]
    public async Task<ActionResult<LiveOperationsRoadEdgeDto>> CreateRoadEdge([FromQuery] Guid? factoryId, [FromBody] UpsertRoadEdgeRequestDto request, CancellationToken ct) =>
        Created(string.Empty, await _crud.CreateRoadEdgeAsync(factoryId, request, ct));

    [HttpGet("road-network/validate")]
    public async Task<ActionResult<RoadNetworkValidationDto>> ValidateRoadNetwork([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _crud.ValidateRoadNetworkAsync(factoryId, ct));

    [HttpGet("provisioning/contexts")]
    public async Task<ActionResult<IReadOnlyList<ProvisionedContextSummaryDto>>> ListProvisionedContexts([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _crud.ListProvisionedContextsAsync(factoryId, ct));

    [HttpGet("validation/dataset-report")]
    public async Task<ActionResult<FactoryDatasetValidationReportDto>> GetDatasetValidationReport([FromQuery] Guid? factoryId, CancellationToken ct) =>
        Ok(await _validation.ValidateFactoryDatasetAsync(factoryId, ct));

    [HttpGet("pilot/feedback")]
    public async Task<ActionResult<IReadOnlyList<PilotFeedbackDto>>> ListPilotFeedback(
        [FromQuery] Guid? factoryId,
        [FromQuery] string? status,
        [FromQuery] string? category,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50,
        CancellationToken ct = default) =>
        Ok(await _feedback.AdminListFeedbackAsync(factoryId, status, category, page, pageSize, ct));

    [HttpPatch("pilot/feedback/{feedbackId:guid}")]
    public async Task<ActionResult<PilotFeedbackDto>> ReviewPilotFeedback(
        Guid feedbackId,
        [FromQuery] Guid? factoryId,
        [FromBody] ReviewPilotFeedbackRequestDto request,
        CancellationToken ct) =>
        Ok(await _feedback.AdminReviewFeedbackAsync(feedbackId, factoryId, request, ct));
}
