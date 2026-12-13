using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Core.Mirroring;
using GiteaMirrorBot.Telegram.Forms;
using Microsoft.Extensions.DependencyInjection;
using TelegramBotBase.Factories;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Tests;

/// <summary>
/// The real DI graph of a single bot run. Forms are created through TelegramBotBase's
/// <see cref="ServiceProviderFormFactory"/> – the same way the running bot does – so their
/// constructor dependencies and <c>NavigateTo&lt;T&gt;()</c> work. Nothing here talks to Telegram:
/// <c>TopicSender</c> stays unattached, which is how the tests tell "the message reached the
/// service" from "the message was dropped".
/// </summary>
internal sealed class BotContainer : IDisposable
{
    public const long AdminChat = 555000111;

    private readonly ServiceProvider _provider;
    private readonly ServiceProviderFormFactory _forms;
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
        _forms = new ServiceProviderFormFactory(typeof(StartForm), _provider);

        Approvals = _provider.GetRequiredService<ChatApprovalStore>();
        Questions = _provider.GetRequiredService<PendingRequestStore>();
    }

    /// <summary>Creates a form with its dependencies, exactly like the running bot.</summary>
    public TForm Create<TForm>() where TForm : FormBase => _forms.CreateForm<TForm>();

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
