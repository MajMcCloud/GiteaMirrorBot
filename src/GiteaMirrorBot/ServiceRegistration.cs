using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Core.Gitea;
using GiteaMirrorBot.Core.Mirroring;
using GiteaMirrorBot.Telegram;
using GiteaMirrorBot.Telegram.Chats;
using GiteaMirrorBot.Telegram.Mirroring;
using GiteaMirrorBot.Telegram.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GiteaMirrorBot;

/// <summary>
/// Registers the services – extracted so it can be validated by automated tests
/// (see GiteaMirrorBot.Tests). The settings are read by <see cref="SettingsReader"/>.
/// </summary>
public static class ServiceRegistration
{
    /// <param name="contentRoot">Used to resolve a relative <c>Storage:LocalConfigFile</c>.</param>
    public static void AddGiteaMirrorBotServices(this IServiceCollection services, AppSettings settings, string contentRoot)
    {
        services.AddSingleton(Options.Create(settings));
        services.AddSingleton(settings);

        services.AddSingleton<TopicSender>();
        services.AddSingleton<PendingRequestStore>();

        // SA-03/SA-04 – chat allowlist, access decision and the approval question. The allowlist
        // lives in the same local settings file the setup assistant writes.
        services.AddSingleton(sp => new ChatRegistry(
            settings.ResolveLocalConfigFile(contentRoot),
            settings,
            sp.GetRequiredService<ILogger<ChatRegistry>>()));
        services.AddSingleton<ChatAccessPolicy>();
        services.AddSingleton<ChatApprovalStore>();
        services.AddSingleton<ChatApprovalService>();
        services.AddSingleton<LinkWatcher>();

        services.AddHttpClient("gitea", client => client.Timeout = TimeSpan.FromMinutes(5));
        services.AddSingleton<GiteaApiClient>();
        services.AddSingleton<GiteaCatalogService>();

        services.AddSingleton<BackupService>();
        services.AddSingleton<NotificationRouter>();

        services.AddSingleton(sp => new BotServices
        {
            Sender = sp.GetRequiredService<TopicSender>(),
            Backup = sp.GetRequiredService<BackupService>(),
            Store = sp.GetRequiredService<PendingRequestStore>(),
            Registry = sp.GetRequiredService<ChatRegistry>(),
            Policy = sp.GetRequiredService<ChatAccessPolicy>(),
            Approval = sp.GetRequiredService<ChatApprovalService>(),
            Watcher = sp.GetRequiredService<LinkWatcher>(),
            Settings = settings,
            LoggerFactory = sp.GetRequiredService<ILoggerFactory>()
        });
    }
}
