namespace CampusCare.Domain.Enums;

public static class Roles
{
    public const string Student = "Student";
    public const string Staff = "Staff";
    public const string DepartmentHead = "DepartmentHead";
    public const string Admin = "Admin";
    public const string SuperAdmin = "SuperAdmin";

    public static readonly string[] All = [Student, Staff, DepartmentHead, Admin, SuperAdmin];
}
