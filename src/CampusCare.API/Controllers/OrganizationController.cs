using CampusCare.Application.Dtos;
using CampusCare.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CampusCare.API.Controllers;

[ApiController]
[Authorize]
[Route("api")]
public class OrganizationController(IOrganizationService org, IUserService users) : ControllerBase
{
    [HttpGet("departments")]
    public async Task<ActionResult<IReadOnlyList<DepartmentDto>>> Departments(CancellationToken ct)
        => Ok(await org.GetDepartmentsAsync(ct));

    [HttpPost("departments"), Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<ActionResult<DepartmentDto>> CreateDepartment(CreateDepartmentRequest request, CancellationToken ct)
        => Ok(await org.CreateDepartmentAsync(request, ct));

    [HttpPost("categories"), Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<ActionResult<CategoryDto>> CreateCategory(CreateCategoryRequest request, CancellationToken ct)
        => Ok(await org.CreateCategoryAsync(request, ct));

    [HttpGet("locations")]
    public async Task<ActionResult<IReadOnlyList<LocationDto>>> Locations([FromQuery] string? building, CancellationToken ct)
        => Ok(await org.GetLocationsAsync(building, ct));

    [HttpPost("locations"), Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<ActionResult<LocationDto>> CreateLocation(CreateLocationRequest request, CancellationToken ct)
        => Ok(await org.CreateLocationAsync(request, ct));

    /// <summary>Resolve the QR code printed on a wall to its location (used to pre-fill the complaint form).</summary>
    [HttpGet("locations/qr/{token}"), AllowAnonymous]
    public async Task<ActionResult<LocationDto>> LocationByQr(string token, CancellationToken ct)
        => Ok(await org.GetLocationByQrAsync(token, ct));

    // ----- users -----
    [HttpGet("users/me")]
    public async Task<ActionResult<UserDto>> Me(CancellationToken ct) => Ok(await users.GetMeAsync(ct));

    [HttpGet("users"), Authorize(Roles = "DepartmentHead,Admin,SuperAdmin")]
    public async Task<ActionResult<IReadOnlyList<UserDto>>> ListUsers([FromQuery] string? role, [FromQuery] int? departmentId, CancellationToken ct)
        => Ok(await users.ListAsync(role, departmentId, ct));

    [HttpPost("users"), Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<ActionResult<UserDto>> CreateUser(CreateUserRequest request, CancellationToken ct)
        => Ok(await users.CreateAsync(request, ct));

    [HttpPut("users/me/availability"), Authorize(Roles = "Staff,DepartmentHead")]
    public async Task<ActionResult<UserDto>> SetAvailability([FromBody] AvailabilityRequest body, CancellationToken ct)
        => Ok(await users.SetAvailabilityAsync(body.IsAvailable, ct));

    [HttpPut("users/{id:int}/active"), Authorize(Roles = "Admin,SuperAdmin")]
    public async Task<ActionResult<UserDto>> SetActive(int id, [FromBody] ActiveRequest body, CancellationToken ct)
        => Ok(await users.SetActiveAsync(id, body.IsActive, ct));
}

public record AvailabilityRequest(bool IsAvailable);
public record ActiveRequest(bool IsActive);
