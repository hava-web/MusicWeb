namespace MusicWeb.Api.Email;

/// <summary>
/// Development sender: writes the message (including its link) to the log instead of sending it.
/// The log then contains live verification/reset links, so replace this before production.
/// </summary>
public sealed class ConsoleEmailSender(ILogger<ConsoleEmailSender> logger) : IEmailSender
{
    public Task SendAsync(string to, string subject, string body)
    {
        logger.LogInformation("Email to {To}: {Subject}\n{Body}", to, subject, body);
        return Task.CompletedTask;
    }
}
