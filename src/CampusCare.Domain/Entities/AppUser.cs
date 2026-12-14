using Microsoft.AspNetCore.Identity;

namespace CampusCare.Domain.Entities;

public class AppUser : IdentityUser<int>
{
    public string FullName { get; set; } = string.Empty;

    /// <summary>Roll number for students / employee code for staff.</summary>
    public string? ExternalId { get; set; }

    public int? DepartmentId { get; set; }
    public Department? Department { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Staff can mark themselves unavailable (leave); auto-assignment skips them.</summary>
    public bool IsAvailable { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
