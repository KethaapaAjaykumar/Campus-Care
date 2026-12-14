using CampusCare.Application.Common;
using CampusCare.Application.Interfaces;
using CampusCare.Application.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CampusCare.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<SlaOptions>(configuration.GetSection("Sla"));
        services.AddMemoryCache();
        services.AddSingleton<IClock, SystemClock>();

        services.AddScoped<ITicketService, TicketService>();
        services.AddScoped<IAssignmentService, AssignmentService>();
        services.AddScoped<ISlaService, SlaService>();
        services.AddScoped<IEscalationService, EscalationService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IDuplicateDetectionService, DuplicateDetectionService>();
        services.AddScoped<ICategoryClassifier, CategoryClassifier>();
        services.AddScoped<IAnalyticsService, AnalyticsService>();
        services.AddScoped<INetworkService, NetworkService>();
        services.AddScoped<IWorkOrderService, WorkOrderService>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        return services;
    }
}
