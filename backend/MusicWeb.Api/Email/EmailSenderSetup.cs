namespace MusicWeb.Api.Email;

/// <summary>
/// <see cref="ConsoleEmailSender"/> logs live verification and reset links, so it is registered only in
/// Development. Any other environment must register a real <see cref="IEmailSender"/>, or startup fails.
/// </summary>
public static class EmailSenderSetup
{
    public static IServiceCollection AddEmailSender(this IServiceCollection services, bool isDevelopment)
    {
        if (isDevelopment) services.AddSingleton<IEmailSender, ConsoleEmailSender>();
        return services;
    }

    public static void EnsureConfigured(IServiceProvider services)
    {
        if (services.GetService<IEmailSender>() is not null) return;
        throw new InvalidOperationException(
            "No email sender is configured: IEmailSender is not registered. ConsoleEmailSender is used only in " +
            "Development (it logs live verification and reset links); register a real email sender outside Development.");
    }
}
