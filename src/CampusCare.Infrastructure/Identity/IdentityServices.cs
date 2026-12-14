using System.Security.Claims;
using System.Text;
using CampusCare.Application.Common;
using CampusCare.Application.Dtos;
using CampusCare.Application.Interfaces;
using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;
using CampusCare.Domain.Exceptions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CampusCare.Infrastructure.Identity;

public class AuthService(UserManager<AppUser> users, IAppDbContext db, IOptions<JwtOptions> jwt, IClock clock) : IAuthService
{
    /// <summary>Self-registration always creates a Student. Staff and admins are created by admins.</summary>
    public async Task<AuthResponse> RegisterAsync(RegisterRequest r, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(r.FullName)) throw new BusinessRuleException("Full name is required.");
        if (string.IsNullOrWhiteSpace(r.Email) || !r.Email.Contains('@')) throw new BusinessRuleException("A valid email is required.");

        var user = new AppUser
        {
            UserName = r.Email.Trim(),
            Email = r.Email.Trim(),
            FullName = r.FullName.Trim(),
            ExternalId = r.StudentId?.Trim(),
            CreatedAt = clock.UtcNow
        };

        var result = await users.CreateAsync(user, r.Password);
        if (!result.Succeeded)
            throw new BusinessRuleException(string.Join(" ", result.Errors.Select(e => e.Description)));

        await users.AddToRoleAsync(user, Roles.Student);
        return await BuildResponseAsync(user, Roles.Student);
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest r, CancellationToken ct = default)
    {
        var user = await users.FindByEmailAsync(r.Email?.Trim() ?? "");

        // Same message for "unknown user" and "wrong password" so the API does not reveal which emails exist.
        if (user is null || !user.IsActive || !await users.CheckPasswordAsync(user, r.Password ?? ""))
            throw new AuthenticationFailedException();

        var role = (await users.GetRolesAsync(user)).FirstOrDefault() ?? Roles.Student;
        return await BuildResponseAsync(user, role);
    }

    private async Task<AuthResponse> BuildResponseAsync(AppUser user, string role)
    {
        var options = jwt.Value;
        var expires = clock.UtcNow.AddMinutes(options.ExpiryMinutes);

        var claims = new List<Claim>
        {
            new("sub", user.Id.ToString()),
            new("email", user.Email ?? ""),
            new("name", user.FullName),
            new("role", role)
        };
        if (user.DepartmentId is int dept) claims.Add(new Claim("dept", dept.ToString()));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Issuer = options.Issuer,
            Audience = options.Audience,
            Expires = expires,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Key)), SecurityAlgorithms.HmacSha256)
        };

        var token = new JsonWebTokenHandler().CreateToken(descriptor);
        var deptName = user.DepartmentId is null ? null
            : await db.Departments.Where(d => d.Id == user.DepartmentId).Select(d => d.Name).FirstOrDefaultAsync();

        return new AuthResponse(token, expires,
            new UserDto(user.Id, user.FullName, user.Email ?? "", role, user.DepartmentId, deptName, user.IsAvailable, user.IsActive));
    }
}

public class UserService(UserManager<AppUser> users, IAppDbContext db, ICurrentUser current, IAuditService audit, IClock clock) : IUserService
{
    public async Task<IReadOnlyList<UserDto>> ListAsync(string? role, int? departmentId, CancellationToken ct = default)
    {
        // Department heads only see their own department's people.
        if (current.Role == Roles.DepartmentHead) departmentId = current.DepartmentId;

        var query = (role is null
            ? db.Users.AsNoTracking()
            : db.InRole(role).AsNoTracking());
        if (departmentId is not null) query = query.Where(u => u.DepartmentId == departmentId);

        var list = await query.Include(u => u.Department).OrderBy(u => u.FullName).Take(500).ToListAsync(ct);
        var roleMap = await (from ur in db.UserRoles
                             join r in db.Roles on ur.RoleId equals r.Id
                             select new { ur.UserId, r.Name }).ToDictionaryAsync(x => x.UserId, x => x.Name!, ct);

        return list.Select(u => ToDto(u, roleMap.GetValueOrDefault(u.Id, ""))).ToList();
    }

    public async Task<UserDto> GetMeAsync(CancellationToken ct = default)
    {
        var id = current.RequireId();
        var user = await db.Users.AsNoTracking().Include(u => u.Department).FirstOrDefaultAsync(u => u.Id == id, ct)
                   ?? throw new NotFoundException("User not found.");
        return ToDto(user, current.Role ?? "");
    }

    public async Task<UserDto> CreateAsync(CreateUserRequest r, CancellationToken ct = default)
    {
        if (!Roles.All.Contains(r.Role)) throw new BusinessRuleException("Unknown role.");
        if (r.Role is Roles.Admin or Roles.SuperAdmin && current.Role != Roles.SuperAdmin)
            throw new ForbiddenException("Only a super admin can create admins.");
        if (r.Role is Roles.Staff or Roles.DepartmentHead)
        {
            if (r.DepartmentId is null) throw new BusinessRuleException("Staff and department heads need a department.");
            if (!await db.Departments.AnyAsync(d => d.Id == r.DepartmentId, ct)) throw new NotFoundException("Department not found.");
        }

        var user = new AppUser
        {
            UserName = r.Email.Trim(),
            Email = r.Email.Trim(),
            FullName = r.FullName.Trim(),
            ExternalId = r.ExternalId,
            DepartmentId = r.DepartmentId,
            CreatedAt = clock.UtcNow
        };

        var result = await users.CreateAsync(user, r.Password);
        if (!result.Succeeded) throw new BusinessRuleException(string.Join(" ", result.Errors.Select(e => e.Description)));
        await users.AddToRoleAsync(user, r.Role);

        audit.Log("UserCreated", nameof(AppUser), user.Id.ToString(), $"{user.Email} as {r.Role}");
        await db.SaveChangesAsync(ct);
        return ToDto(user, r.Role);
    }

    public async Task<UserDto> SetAvailabilityAsync(bool isAvailable, CancellationToken ct = default)
    {
        var id = current.RequireId();
        var user = await db.Users.Include(u => u.Department).FirstAsync(u => u.Id == id, ct);
        user.IsAvailable = isAvailable;
        await db.SaveChangesAsync(ct);
        return ToDto(user, current.Role ?? "");
    }

    public async Task<UserDto> SetActiveAsync(int userId, bool isActive, CancellationToken ct = default)
    {
        var user = await db.Users.Include(u => u.Department).FirstOrDefaultAsync(u => u.Id == userId, ct)
                   ?? throw new NotFoundException("User not found.");
        var role = (await users.GetRolesAsync(user)).FirstOrDefault() ?? "";
        if (role is Roles.Admin or Roles.SuperAdmin && current.Role != Roles.SuperAdmin)
            throw new ForbiddenException("Only a super admin can change admin accounts.");

        user.IsActive = isActive;
        audit.Log(isActive ? "UserActivated" : "UserDeactivated", nameof(AppUser), user.Id.ToString());
        await db.SaveChangesAsync(ct);
        return ToDto(user, role);
    }

    private static UserDto ToDto(AppUser u, string role) =>
        new(u.Id, u.FullName, u.Email ?? "", role, u.DepartmentId, u.Department?.Name, u.IsAvailable, u.IsActive);
}
