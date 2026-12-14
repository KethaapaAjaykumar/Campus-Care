using CampusCare.Application.Common;
using CampusCare.Domain.Entities;
using CampusCare.Domain.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CampusCare.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<int>, int>(options), IAppDbContext
{
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Location> Locations => Set<Location>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketAssignment> TicketAssignments => Set<TicketAssignment>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();
    public DbSet<TicketAttachment> TicketAttachments => Set<TicketAttachment>();
    public DbSet<TicketHistory> TicketHistory => Set<TicketHistory>();
    public DbSet<Escalation> Escalations => Set<Escalation>();
    public DbSet<Feedback> Feedbacks => Set<Feedback>();
    public DbSet<SlaConfiguration> SlaConfigurations => Set<SlaConfiguration>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<WorkOrder> WorkOrders => Set<WorkOrder>();
    public DbSet<NetworkMeasurement> NetworkMeasurements => Set<NetworkMeasurement>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    /// <summary>MySQL returns DateTime with Kind=Unspecified; mark everything as UTC so JSON gets a trailing 'Z'.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        // Friendly table names for the Identity tables.
        b.Entity<AppUser>().ToTable("Users");
        b.Entity<IdentityRole<int>>().ToTable("Roles");
        b.Entity<IdentityUserRole<int>>().ToTable("UserRoles");
        b.Entity<IdentityUserClaim<int>>().ToTable("UserClaims");
        b.Entity<IdentityUserLogin<int>>().ToTable("UserLogins");
        b.Entity<IdentityUserToken<int>>().ToTable("UserTokens");
        b.Entity<IdentityRoleClaim<int>>().ToTable("RoleClaims");

        b.Entity<AppUser>(e =>
        {
            e.Property(u => u.FullName).HasMaxLength(120).IsRequired();
            e.Property(u => u.ExternalId).HasMaxLength(30);
            e.HasOne(u => u.Department).WithMany(d => d.Users).HasForeignKey(u => u.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Department>(e =>
        {
            e.Property(d => d.Name).HasMaxLength(100).IsRequired();
            e.Property(d => d.Code).HasMaxLength(10).IsRequired();
            e.Property(d => d.Email).HasMaxLength(150);
            e.HasIndex(d => d.Code).IsUnique();
        });

        b.Entity<Category>(e =>
        {
            e.Property(c => c.Name).HasMaxLength(100).IsRequired();
            e.Property(c => c.Keywords).HasMaxLength(500);
            e.Property(c => c.DefaultPriority).HasConversion<string>().HasMaxLength(20);
            e.HasOne(c => c.Department).WithMany(d => d.Categories).HasForeignKey(c => c.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Location>(e =>
        {
            e.Property(l => l.Building).HasMaxLength(100).IsRequired();
            e.Property(l => l.Room).HasMaxLength(50).IsRequired();
            e.Property(l => l.QrToken).HasMaxLength(36).IsRequired();
            e.HasIndex(l => l.QrToken).IsUnique();
            e.HasIndex(l => new { l.Building, l.Floor, l.Room });
            e.Ignore(l => l.DisplayName);
        });

        b.Entity<Ticket>(e =>
        {
            e.Property(t => t.TicketNumber).HasMaxLength(20).IsRequired();
            e.Property(t => t.Title).HasMaxLength(200).IsRequired();
            e.Property(t => t.Description).HasMaxLength(4000).IsRequired();
            e.Property(t => t.ResolutionNote).HasMaxLength(2000);
            e.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(t => t.Priority).HasConversion<string>().HasMaxLength(20);
            e.Property(t => t.ConcurrencyStamp).IsConcurrencyToken();
            e.Ignore(t => t.IsOpen);

            e.HasIndex(t => t.TicketNumber).IsUnique();
            e.HasIndex(t => new { t.Status, t.DepartmentId });
            e.HasIndex(t => new { t.AssignedToId, t.Status });
            e.HasIndex(t => t.CreatedById);
            e.HasIndex(t => t.CreatedAt);
            e.HasIndex(t => new { t.IsSlaBreached, t.Status });

            e.HasOne(t => t.Category).WithMany().HasForeignKey(t => t.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Department).WithMany().HasForeignKey(t => t.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.Location).WithMany().HasForeignKey(t => t.LocationId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.CreatedBy).WithMany().HasForeignKey(t => t.CreatedById).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.AssignedTo).WithMany().HasForeignKey(t => t.AssignedToId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(t => t.DuplicateOf).WithMany().HasForeignKey(t => t.DuplicateOfTicketId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TicketAssignment>(e =>
        {
            e.Property(a => a.Reason).HasMaxLength(500);
            e.HasOne(a => a.Ticket).WithMany(t => t.Assignments).HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.AssignedTo).WithMany().HasForeignKey(a => a.AssignedToId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(a => a.AssignedBy).WithMany().HasForeignKey(a => a.AssignedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TicketComment>(e =>
        {
            e.Property(c => c.Message).HasMaxLength(2000).IsRequired();
            e.HasOne(c => c.Ticket).WithMany(t => t.Comments).HasForeignKey(c => c.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.User).WithMany().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TicketAttachment>(e =>
        {
            e.Property(a => a.FileName).HasMaxLength(255).IsRequired();
            e.Property(a => a.FilePath).HasMaxLength(500).IsRequired();
            e.Property(a => a.ContentType).HasMaxLength(100);
            e.HasOne(a => a.Ticket).WithMany(t => t.Attachments).HasForeignKey(a => a.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.UploadedBy).WithMany().HasForeignKey(a => a.UploadedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<TicketHistory>(e =>
        {
            e.ToTable("TicketHistory");
            e.Property(h => h.OldStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(h => h.NewStatus).HasConversion<string>().HasMaxLength(20);
            e.Property(h => h.Note).HasMaxLength(1000);
            e.HasOne(h => h.Ticket).WithMany(t => t.History).HasForeignKey(h => h.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(h => h.ChangedBy).WithMany().HasForeignKey(h => h.ChangedById).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Escalation>(e =>
        {
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasOne(x => x.Ticket).WithMany(t => t.Escalations).HasForeignKey(x => x.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.EscalatedTo).WithMany().HasForeignKey(x => x.EscalatedToId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Feedback>(e =>
        {
            e.Property(f => f.Comment).HasMaxLength(1000);
            e.HasIndex(f => f.TicketId).IsUnique();
            e.HasOne(f => f.Ticket).WithOne(t => t.Feedback).HasForeignKey<Feedback>(f => f.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(f => f.User).WithMany().HasForeignKey(f => f.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SlaConfiguration>(e =>
        {
            e.Property(s => s.Priority).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(s => s.Priority).IsUnique();
        });

        b.Entity<Notification>(e =>
        {
            e.Property(n => n.Title).HasMaxLength(150).IsRequired();
            e.Property(n => n.Message).HasMaxLength(1000).IsRequired();
            e.Property(n => n.Type).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(n => new { n.UserId, n.IsRead });
            e.HasIndex(n => new { n.SendEmail, n.EmailSent });
            e.HasOne(n => n.User).WithMany().HasForeignKey(n => n.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(n => n.Ticket).WithMany().HasForeignKey(n => n.TicketId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<WorkOrder>(e =>
        {
            e.Property(w => w.WorkOrderNumber).HasMaxLength(20).IsRequired();
            e.Property(w => w.Description).HasMaxLength(1000).IsRequired();
            e.Property(w => w.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(w => w.MaterialsCost).HasPrecision(10, 2);
            e.HasIndex(w => w.WorkOrderNumber).IsUnique();
            e.HasOne(w => w.Ticket).WithMany(t => t.WorkOrders).HasForeignKey(w => w.TicketId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(w => w.AssignedTo).WithMany().HasForeignKey(w => w.AssignedToId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<NetworkMeasurement>(e =>
        {
            e.Property(m => m.Source).HasConversion<string>().HasMaxLength(20);
            e.HasIndex(m => new { m.LocationId, m.MeasuredAt });
            e.HasOne(m => m.Location).WithMany().HasForeignKey(m => m.LocationId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<AuditLog>(e =>
        {
            e.Property(a => a.Action).HasMaxLength(60).IsRequired();
            e.Property(a => a.EntityName).HasMaxLength(60).IsRequired();
            e.Property(a => a.EntityId).HasMaxLength(40);
            e.Property(a => a.Details).HasMaxLength(1000);
            e.HasIndex(a => new { a.EntityName, a.EntityId });
            e.HasIndex(a => a.CreatedAt);
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // Every ticket write gets a fresh concurrency stamp. If two people modify the same ticket
        // concurrently, the second UPDATE ... WHERE ConcurrencyStamp = @old matches 0 rows and EF
        // throws DbUpdateConcurrencyException (mapped to HTTP 409 by the API).
        foreach (var entry in ChangeTracker.Entries<Ticket>().Where(e => e.State is EntityState.Added or EntityState.Modified))
            entry.Entity.ConcurrencyStamp = Guid.NewGuid();

        return base.SaveChangesAsync(cancellationToken);
    }
}

public class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
    v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : v,
    v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

public class NullableUtcDateTimeConverter() : ValueConverter<DateTime?, DateTime?>(
    v => v.HasValue && v.Value.Kind == DateTimeKind.Local ? v.Value.ToUniversalTime() : v,
    v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
