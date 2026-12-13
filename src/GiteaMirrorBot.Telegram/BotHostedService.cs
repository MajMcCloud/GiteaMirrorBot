using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Core.Mirroring;
using GiteaMirrorBot.Telegram.Chats;
using GiteaMirrorBot.Telegram.Forms;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types.Enums;
using TelegramBotBase;
using TelegramBotBase.Args;
using TelegramBotBase.Builder;
using TelegramBotBase.Commands;

namespace GiteaMirrorBot.Telegram;

/// <summary>
/// Hosts the Telegram bot in the same process as the Minimal API (SKILL.md §17).
/// </summary>
public sealed class BotHostedService : IHostedService
{
    private readonly ILogger<BotHostedService> _log;
    private readonly TopicSender _sender;
    private readonly PendingRequestStore _store;
    private readonly AppSettings _settings;
    private readonly ChatRegistry _registry;
    private readonly ChatAccessPolicy _policy;
    private readonly ChatApprovalService _approval;
    private readonly IServiceProvider _services;
    private BotBase? _bot;

    public BotHostedService(
        IOptions<AppSettings> settings,
        TopicSender sender,
        PendingRequestStore store,
        ChatRegistry registry,
        ChatAccessPolicy policy,
        ChatApprovalService approval,
        IServiceProvider services,
        ILogger<BotHostedService> log)
    {
        _settings = settings.Value;
        _sender = sender;
        _store = store;
        _registry = registry;
        _policy = policy;
        _approval = approval;
        _services = services;
        _log = log;
    }

    public BotBase? Bot => _bot;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var bot = BotBaseBuilder
            .Create()
            .WithAPIKey(_settings.Telegram.ApiKey)
            .DefaultMessageLoop()
            .WithServiceProvider<StartForm>(_services)
            .NoProxy(throwPendingUpdates: true)
            .CustomCommands(a =>
            {
                a.Start("Starts the bot");
                a.Add("help", "Shows how to use the bot");
                a.Add("status", "Shows bot and endpoint status");
                a.Add("chats", "Lists the released chats (admins)");
                a.Add("pending", "Lists the open approval questions (admins)");
            })
            .NoSerialization()
            .UseEnglish()
            .UseSingleThread()
            .Build();

        bot.Exception += (_, e) =>
            _log.LogError(e.Error, "Bot exception (chat {DeviceId}, command {Command})", e.DeviceId, e.Command);

        bot.UnhandledCall += (_, e) =>
            _log.LogWarning("Unhandled callback: {RawData} (chat {DeviceId})", e.RawData, e.DeviceId);

        bot.BotCommand += async (_, e) =>
        {
            var chatId = e.OriginalMessage?.Chat?.Id ?? e.DeviceId;

            switch (e.Command)
            {
                case "/help":
                case "/status":
                    // SA-03/TA-13: a chat the bot may not work in gets no answer at all.
                    if (!_policy.IsAllowed(chatId))
                    {
                        _log.LogInformation("Discarded {Command} from chat {ChatId} - {Reason}.",
                            e.Command, chatId, ChatAccessPolicy.Describe(_policy.Decide(chatId)));
                        e.Handled = true;
                        return;
                    }

                    var text = e.Command == "/help" ? HelpForm.BuildText(_settings) : BuildStatusText();
                    await e.Device.Send(text, replyTo: e.Device.LastMessageId, parseMode: ParseMode.Html);
                    e.Handled = true;
                    return;

                case "/chats":
                case "/pending":
                case "/approve":
                case "/deny":
                case "/forget":
                    if (!_policy.IsAdmin(chatId))
                    {
                        _log.LogInformation("Discarded {Command} from non-admin chat {ChatId}.", e.Command, chatId);
                        e.Handled = true;
                        return;
                    }

                    await SendAdminReportAsync(e, chatId);
                    e.Handled = true;
                    return;
            }
        };

        _sender.Attach(bot);
        _bot = bot;

        try
        {
            await bot.UploadBotCommands();
        }
        catch (ApiRequestException ex) when (ex.ErrorCode == 401)
        {
            // The first call to Telegram: a rejected token means polling cannot work either.
            _log.LogError(
                "Telegram rejected the bot token (401 Unauthorized). Check Telegram:ApiKey / API_KEY " +
                "or run the assistant with --setup.");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Bot commands could not be uploaded (polling continues).");
        }

        await bot.Start();
        _log.LogInformation("Telegram bot is running.");
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_bot is null)
            return;

        var pruned = _store.Prune(TimeSpan.FromHours(2));
        if (pruned > 0)
            _log.LogInformation("Discarded {Count} orphaned pending requests.", pruned);

        var expired = _approval.PruneExpired();
        if (expired > 0)
            _log.LogInformation("Discarded {Count} unanswered approval questions.", expired);

        try
        {
            await _bot.Stop();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Bot could not be shut down cleanly.");
        }

        _log.LogInformation("Telegram bot stopped.");
    }

    private string BuildStatusText()
    {
        var webhook = $"{_settings.Http.Urls.TrimEnd('/')}{AppSettings.WebhookPath}";
        var topic = _settings.Telegram.TopicId > 0 ? _settings.Telegram.TopicId.ToString() : "General";

        return
            $"<b>{Html.Escape(_settings.Instance.Name)} - Status</b>" + Environment.NewLine +
            $"Group: <code>{_settings.Telegram.GroupId}</code>" + Environment.NewLine +
            $"Topic: <code>{topic}</code>" + Environment.NewLine +
            $"Gitea Mirror: <code>{Html.Escape(_settings.Gitea.BaseUrl)}</code>" + Environment.NewLine +
            $"Webhook: <code>{webhook}</code>" + Environment.NewLine +
            $"Pending requests: <code>{_store.Count}</code>" + Environment.NewLine +
            $"Released chats: <code>{_registry.Approved.Count}</code>" + Environment.NewLine +
            $"Approval: <code>{(_approval.IsEnabled ? "on" : "off (stealth)")}</code>";
    }

    /// <summary>
    /// SA-04 – the admin side of the approval flow. /approve and /deny take the same route as the
    /// inline buttons, so a decision cannot be taken twice.
    /// </summary>
    private async Task SendAdminReportAsync(BotCommandEventArgs e, long chatId)
    {
        var text = e.Command switch
        {
            "/chats" => BuildChatListText(),
            "/pending" => BuildPendingText(),
            "/approve" or "/deny" => await DecideAsync(e, chatId, approve: e.Command == "/approve"),
            "/forget" => ForgetChat(e),
            _ => "Unknown command."
        };

        await e.Device.Send(text, replyTo: e.Device.LastMessageId, parseMode: ParseMode.Html);
    }

    private string BuildChatListText()
    {
        var approved = _registry.Approved;
        var denied = _registry.Denied;

        var text = $"<b>Released chats ({_settings.Instance.Name})</b>" + Environment.NewLine;

        text += approved.Count == 0
            ? "  none" + Environment.NewLine
            : approved.Select(ChatLine).Aggregate(string.Empty, (acc, line) => acc + line + Environment.NewLine);

        if (denied.Count > 0)
        {
            text += Environment.NewLine + "<b>Declined chats</b>" + Environment.NewLine;
            text += denied.Select(ChatLine).Aggregate(string.Empty, (acc, line) => acc + line + Environment.NewLine);
        }

        return text.TrimEnd();
    }

    /// <summary>An id that was only read from the settings file has no type until the chat writes once.</summary>
    private static string ChatLine(ChatRecord chat)
        => $"  <code>{chat.ChatId}</code> – {Html.Escape(chat.DisplayName)}"
           + (string.IsNullOrWhiteSpace(chat.Type) ? string.Empty : $" ({chat.Type})");

    private string BuildPendingText()
    {
        var open = _approval.Open();

        var text = $"<b>Open approval questions ({_settings.Instance.Name})</b>" + Environment.NewLine;

        if (open.Count == 0)
            return text + "  none";

        foreach (var request in open)
        {
            text +=
                $"  <code>{request.Id}</code> – {Html.Escape(request.DisplayName)} " +
                $"(<code>{request.ChatId}</code>, {request.ChatType}, {request.CreatedUtc.ToLocalTime():HH:mm})" +
                Environment.NewLine;
        }

        text += Environment.NewLine + "/approve &lt;id&gt; or /deny &lt;id&gt;";
        return text.TrimEnd();
    }

    private async Task<string> DecideAsync(BotCommandEventArgs e, long adminChatId, bool approve)
    {
        var id = e.Parameters.FirstOrDefault() ?? string.Empty;
        if (id.Length == 0)
            return "Usage: /approve &lt;id&gt; – see /pending";

        var prefix = approve ? ChatApprovalService.ApprovePrefix : ChatApprovalService.DenyPrefix;
        var result = await _approval.HandleCallbackAsync(prefix + id, adminChatId);

        return result switch
        {
            ApprovalResult.Accepted => approve ? "Chat approved." : "Chat denied.",
            ApprovalResult.AlreadyDecided => "This chat was already decided.",
            ApprovalResult.NotOpen => $"No open question with the id <code>{Html.Escape(id)}</code>.",
            _ => "Only admin chats can decide this."
        };
    }

    private string ForgetChat(BotCommandEventArgs e)
    {
        var raw = e.Parameters.FirstOrDefault();
        if (!long.TryParse(raw, out var chatId))
            return "Usage: /forget &lt;chat id&gt;";

        if (!_registry.Forget(chatId))
            return $"Chat <code>{chatId}</code> is not listed.";

        return _registry.IsConfigured(chatId)
            ? $"Chat <code>{chatId}</code> removed from the settings file, but it is still set in the environment – remove it there too."
            : $"Chat <code>{chatId}</code> removed from the allowlist.";
    }
}
