using CampusCare.Application.Common;

namespace CampusCare.API.Services;

/// <summary>Reads the authenticated user from the JWT claims of the current request.</summary>
public class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private System.Security.Claims.ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;
    public int? Id => ParseInt("sub");
    public string? Role => Principal?.FindFirst("role")?.Value;
    public int? DepartmentId => ParseInt("dept");

    private int? ParseInt(string claim) =>
        int.TryParse(Principal?.FindFirst(claim)?.Value, out var v) ? v : null;
}
