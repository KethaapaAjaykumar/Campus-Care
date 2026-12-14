using CampusCare.Application.Common;
using CampusCare.Application.Dtos;
using CampusCare.Application.Interfaces;
using CampusCare.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusCare.API.Controllers;

[ApiController]
[Authorize]
[Route("api/tickets")]
public class TicketsController(ITicketService tickets) : ControllerBase
{
    private const long MaxUploadBytes = 5 * 1024 * 1024;

    [HttpGet]
    public async Task<ActionResult<PagedResult<TicketListItemDto>>> List([FromQuery] TicketQuery query, CancellationToken ct)
        => Ok(await tickets.ListAsync(query, ct));

    [HttpPost]
    public async Task<ActionResult<TicketDetailDto>> Create(CreateTicketRequest request, CancellationToken ct)
    {
        var ticket = await tickets.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { id = ticket.Id }, ticket);
    }

    /// <summary>Call while the user types a complaint to warn about similar open tickets.</summary>
    [HttpPost("duplicate-check")]
    public async Task<ActionResult<IReadOnlyList<DuplicateCandidateDto>>> CheckDuplicates(DuplicateCheckRequest request, CancellationToken ct)
        => Ok(await tickets.CheckDuplicatesAsync(request, ct));

    [HttpGet("{id:int}")]
    public async Task<ActionResult<TicketDetailDto>> Get(int id, CancellationToken ct)
        => Ok(await tickets.GetAsync(id, ct));

    [HttpPut("{id:int}")]
    public async Task<ActionResult<TicketDetailDto>> Update(int id, UpdateTicketRequest request, CancellationToken ct)
        => Ok(await tickets.UpdateAsync(id, request, ct));

    /// <summary>Assign / re-assign a ticket (department head or admin).</summary>
    [HttpPost("{id:int}/assign"), Authorize(Roles = "DepartmentHead,Admin,SuperAdmin")]
    public async Task<ActionResult<TicketDetailDto>> Assign(int id, AssignRequest request, CancellationToken ct)
        => Ok(await tickets.AssignAsync(id, request, ct));

    /// <summary>Staff picks up an unassigned ticket. Two simultaneous claims: one wins, the other gets 409.</summary>
    [HttpPost("{id:int}/claim"), Authorize(Roles = "Staff,DepartmentHead")]
    public async Task<ActionResult<TicketDetailDto>> Claim(int id, CancellationToken ct)
        => Ok(await tickets.ClaimAsync(id, ct));

    [HttpPost("{id:int}/status")]
    public async Task<ActionResult<TicketDetailDto>> ChangeStatus(int id, TransitionRequest request, CancellationToken ct)
        => Ok(await tickets.TransitionAsync(id, request, ct));

    [HttpPost("{id:int}/resolve")]
    public async Task<ActionResult<TicketDetailDto>> Resolve(int id, [FromBody] NoteRequest? body, CancellationToken ct)
        => Ok(await tickets.TransitionAsync(id, new TransitionRequest(TicketStatus.Resolved, body?.Note), ct));

    [HttpPost("{id:int}/reopen")]
    public async Task<ActionResult<TicketDetailDto>> Reopen(int id, NoteRequest body, CancellationToken ct)
        => Ok(await tickets.TransitionAsync(id, new TransitionRequest(TicketStatus.Reopened, body.Note), ct));

    [HttpPost("{id:int}/comments")]
    public async Task<ActionResult<CommentDto>> AddComment(int id, CommentRequest request, CancellationToken ct)
        => Ok(await tickets.AddCommentAsync(id, request, ct));

    [HttpPost("{id:int}/feedback")]
    public async Task<ActionResult<FeedbackDto>> Feedback(int id, FeedbackRequest request, CancellationToken ct)
        => Ok(await tickets.SubmitFeedbackAsync(id, request, ct));

    [HttpPost("{id:int}/attachments")]
    [RequestSizeLimit(MaxUploadBytes + 1024 * 1024)]
    public async Task<ActionResult<AttachmentDto>> Upload(int id, IFormFile file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return BadRequest("A file is required.");
        if (file.Length > MaxUploadBytes) return BadRequest("File is larger than 5 MB.");

        await using var stream = file.OpenReadStream();
        return Ok(await tickets.AddAttachmentAsync(id, stream, file.FileName, file.ContentType, file.Length, ct));
    }

    [HttpGet("{id:int}/attachments/{attachmentId:int}")]
    public async Task<IActionResult> Download(int id, int attachmentId, CancellationToken ct)
    {
        var (content, contentType, fileName) = await tickets.GetAttachmentAsync(id, attachmentId, ct);
        return File(content, contentType, fileName);
    }
}

public record NoteRequest(string? Note);
