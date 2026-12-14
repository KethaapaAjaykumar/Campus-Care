
using CampusCare.Application.Common;
using CampusCare.Application.Interfaces;
using CampusCare.Domain.Entities;
using CampusCare.Infrastructure.BackgroundJobs;
using CampusCare.Infrastructure.FileStorage;
using CampusCare.Infrastructure.Identity;
using CampusCare.Infrastructure.Notifications;
using CampusCare.Infrastructure.Persistence;
using CampusCare.Infrastructure.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Pomelo.EntityFrameworkCore.MySql.Infrastructure;

namespace CampusCare.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString =
            configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException(
                "ConnectionStrings:Default is not configured.");

        // MonsterASP.NET uses MariaDB 10.10
        var serverVersion = new MariaDbServerVersion(new Version(10, 10, 0));

        services.AddDbContext<AppDbContext>(options =>
            options.UseMySql(connectionString, serverVersion, mysql =>
            {
                mysql.EnableRetryOnFailure(3);
                mysql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName);
            }));

        services.AddScoped<IAppDbContext>(
            sp => sp.GetRequiredService<AppDbContext>());

        services.AddIdentityCore<AppUser>(options =>
        {
            options.Password.RequiredLength = 8;
            options.Password.RequireDigit = true;
            options.Password.RequireUppercase = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireNonAlphanumeric = false;
            options.User.RequireUniqueEmail = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
        })
        .AddRoles<IdentityRole<int>>()
        .AddEntityFrameworkStores<AppDbContext>();

        services.Configure<JwtOptions>(
            configuration.GetSection("Jwt"));

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserService, UserService>();

        services.AddScoped<IFileStorage, LocalFileStorage>();

        if (!string.IsNullOrWhiteSpace(configuration["Smtp:Host"]))
            services.AddScoped<IEmailSender, SmtpEmailSender>();
        else
            services.AddScoped<IEmailSender, LoggingEmailSender>();

        services.AddHostedService<SlaMonitorService>();

        services.AddScoped<DataSeeder>();
        services.AddScoped<DatabaseInitializer>();

        return services;
    }
}
