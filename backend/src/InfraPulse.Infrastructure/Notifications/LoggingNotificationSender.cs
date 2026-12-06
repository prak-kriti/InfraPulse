using InfraPulse.Application.Common;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace InfraPulse.Infrastructure.Notifications;

/// <summary>
/// v1 has no outbound email (synthetic-data capstone). In Development the reset token is written to the log so
/// the flow can be demonstrated; in other environments only the fact that a reset was requested is logged.
/// </summary>
public sealed partial class LoggingNotificationSender(ILogger<LoggingNotificationSender> logger, IHostEnvironment env) : INotificationSender
{
    public Task SendPasswordResetAsync(string email, string resetToken, CancellationToken ct)
    {
        if (env.IsDevelopment())
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                var encoded = Uri.EscapeDataString(resetToken);
                LogResetDev(logger, email, encoded);
            }
        }
        else
            LogReset(logger);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "[DEV ONLY] Password reset for {Email}. Token (URL-encoded): {Token}")]
    private static partial void LogResetDev(ILogger logger, string email, string token);

    [LoggerMessage(Level = LogLevel.Information, Message = "Password reset requested; email delivery is not configured in v1.")]
    private static partial void LogReset(ILogger logger);
}
