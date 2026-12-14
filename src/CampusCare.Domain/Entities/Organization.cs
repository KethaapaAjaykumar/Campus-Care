using CampusCare.Domain.Enums;

namespace CampusCare.Domain.Entities;

public class Department
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Email { get; set; }
    public bool IsActive { get; set; } = true;

    public List<Category> Categories { get; set; } = new();
    public List<AppUser> Users { get; set; } = new();
}

public class Category
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int DepartmentId { get; set; }
    public Department Department { get; set; } = null!;
    public Priority DefaultPriority { get; set; } = Priority.Medium;

    /// <summary>Comma separated keywords used to auto-classify free-text complaints.</summary>
    public string? Keywords { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Location
{
    public int Id { get; set; }
    public string Building { get; set; } = string.Empty;
    public int Floor { get; set; }
    public string Room { get; set; } = string.Empty;
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }

    /// <summary>Printed as a QR code on the wall; scanning opens a pre-filled complaint form.</summary>
    public string QrToken { get; set; } = Guid.NewGuid().ToString("N");

    public string DisplayName => $"{Building}, Floor {Floor}, {Room}";
}
