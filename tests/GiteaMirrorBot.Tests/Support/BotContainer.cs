using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Core.Mirroring;
using GiteaMirrorBot.Telegram;
using Microsoft.Extensions.DependencyInjection;

namespace GiteaMirrorBot.Tests;

/// <summary>
/// The real DI graph of a single bot run. Our forms resolve everything through
/// <see cref="BotServices.Current"/>, so the container has to be built and published before a form
/// is instantiated. Nothing here talks to Telegram: <c>TopicSender</c> stays unattached, which is how
/// the tests tell "the message reached the service" from "the message was dropped".
/// </summary>
internal sealed class BotContainer : IDisposable
{
    public const long AdminChat = 555000111;

    private readonly ServiceProvider _provider;
    private readonly TempDirectory _directory;

    public BotContainer(IEnumerable<long> allowed, IEnumerable<long> denied, bool approvalEnabled = true)
    {
        _directory = new TempDirectory();

        var settings = new AppSettings
        {
            Instance = new InstanceSettings { Name = "Floh's repo-archive" },
            Telegram = new TelegramSettings
            {
                ApiKey = "123:TEST",
                GroupId = -1001234567890,
                AdminChatIds = [AdminChat],
                AllowedChatIds = allowed.ToList(),
                DeniedChatIds = denied.ToList(),
                ApprovalEnabled = approvalEnabled
            },
            Storage = new StorageSettings { LocalConfigFile = "appsettings.local.json" }
        };

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGiteaMirrorBotServices(settings, _directory.Path);

        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<BotServices>().Publish();

        Approvals = _provider.GetRequiredService<ChatApprovalStore>();
        Questions = _provider.GetRequiredService<PendingRequestStore>();
    }

    /// <summary>Open "may I use this chat?" questions.</summary>
    public ChatApprovalStore Approvals { get; }

    /// <summary>Open "shall I back up this link?" questions.</summary>
    public PendingRequestStore Questions { get; }

    public void Dispose()
    {
        _provider.Dispose();
        _directory.Dispose();
    }
}
