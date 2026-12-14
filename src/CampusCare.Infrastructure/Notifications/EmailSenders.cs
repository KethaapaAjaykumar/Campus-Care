using System.Net;
using System.Net.Mail;
using CampusCare.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace CampusCare.Infrastructure.Notifications;

/// <summary>Development default: writes the email to the log instead of sending it.</summary>
public class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
    {
        logger.LogInformation("EMAIL to {To} | {Subject} | {Body}", toEmail, subject, body);
        return Task.CompletedTask;
    }
}

/// <summary>Used when Smtp:Host is configured.</summary>
public class SmtpEmailSender(IConfiguration config) : IEmailSender
{
    public async Task SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
    {
        var section = config.GetSection("Smtp");
        using var client = new SmtpClient(section["Host"], int.TryParse(section["Port"], out var port) ? port : 587)
        {
            EnableSsl = !string.Equals(section["EnableSsl"], "false", StringComparison.OrdinalIgnoreCase),
            Credentials = string.IsNullOrEmpty(section["User"]) ? null : new NetworkCredential(section["User"], section["Password"])
        };

        using var message = new MailMessage(section["From"] ?? "noreply@campuscare.local", toEmail, subject, body);
        await client.SendMailAsync(message, ct);
    }
}
