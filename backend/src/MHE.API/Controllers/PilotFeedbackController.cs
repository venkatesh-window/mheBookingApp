using Asp.Versioning;
using Microsoft.AspNetCore.Mvc;
using MHE.Application.DTOs;
using MHE.Application.Modules.Admin;
using MHE.Application.Modules.Validation;

namespace MHE.API.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/feedback")]
public sealed class PilotFeedbackController : ControllerBase
{
    private readonly PilotFeedbackService _feedback;
    private readonly IHostEnvironment _env;

    public PilotFeedbackController(PilotFeedbackService feedback, IHostEnvironment env)
    {
        _feedback = feedback;
        _env = env;
    }

    [HttpPost]
    public async Task<ActionResult<PilotFeedbackDto>> Submit(
        [FromBody] CreatePilotFeedbackRequestDto request,
        CancellationToken ct)
    {
        var created = await _feedback.SubmitFeedbackAsync(request, _env.EnvironmentName, ct);
        return CreatedAtAction(nameof(ListMine), new { version = "1" }, created);
    }

    [HttpGet("mine")]
    public async Task<ActionResult<IReadOnlyList<PilotFeedbackDto>>> ListMine(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 25,
        CancellationToken ct = default) =>
        Ok(await _feedback.ListForPortalAsync(page, pageSize, ct));
}
