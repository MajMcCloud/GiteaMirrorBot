using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Core.Mirroring;
using GiteaMirrorBot.Telegram.Chats;
using GiteaMirrorBot.Telegram.Mirroring;
using Microsoft.Extensions.Logging;

namespace GiteaMirrorBot.Telegram;

/// <summary>
/// Access to the DI-built services from the Telegram forms.
/// Forms are created by the TelegramBotBase form factory (not by DI), which is why the
/// composition root is stored here once at startup.
/// </summary>
public sealed class BotServices
{
    private static BotServices? _current;

    public static BotServices Current => _current ?? throw new InvalidOperationException("BotServices was not initialized.");

    public required TopicSender Sender { get; init; }
    public required BackupService Backup { get; init; }
    public required PendingRequestStore Store { get; init; }
    public required AppSettings Settings { get; init; }
    public required ILoggerFactory LoggerFactory { get; init; }

    // SA-03..SA-05 – chat allowlist, access decision, approval flow and link watching
    public required ChatRegistry Registry { get; init; }
    public required ChatAccessPolicy Policy { get; init; }
    public required ChatApprovalService Approval { get; init; }
    public required LinkWatcher Watcher { get; init; }

    /// <summary>Call from startup before the bot starts.</summary>
    public void Publish() => _current = this;
}
