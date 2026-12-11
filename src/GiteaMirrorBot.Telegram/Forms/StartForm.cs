using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Telegram.Chats;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using Telegram.Bot.Types;
using TelegramBotBase.Base;
using TelegramBotBase.DependencyInjection;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Telegram.Forms;

/// <summary>
/// Entry point: routes every chat to the form that belongs to it (SA-05). Foreign groups are
/// still <b>not</b> watched (TA-13) – unknown chats either trigger the approval question for the
/// admins (SA-04) or are ignored completely, which is the stealth mode.
/// </summary>
public class StartForm : SplitterForm
{
    /// <summary>Chats whose decision has already been logged (keeps the log from flooding per message).</summary>
    private static readonly ConcurrentDictionary<long, byte> _loggedChats = new();

    private readonly ChatAccessPolicy _policy;
    private readonly ChatRegistry _registry;
    private readonly ChatApprovalService _approval;
    private readonly ILogger<StartForm> _log;

    public StartForm(
        ChatAccessPolicy policy,
        ChatRegistry registry,
        ChatApprovalService approval,
        ILogger<StartForm> log)
    {
        _policy = policy;
        _registry = registry;
        _approval = approval;
        _log = log;
    }

    public override async Task<bool> Open(MessageResult e)
        => await RouteAsync(e, "private chat");

    public override async Task<bool> OpenGroup(MessageResult e)
        => await RouteAsync(e, "group");

    public override async Task<bool> OpenSupergroup(MessageResult e)
        => await RouteAsync(e, "supergroup");

    public override async Task<bool> OpenChannel(MessageResult e)
        => await RouteAsync(e, "channel");

    /// <summary>
    /// TelegramBotBase invokes <c>Load</c> for every message of a context, and the base class is the
    /// only place that dispatches to <see cref="Open"/>/<see cref="OpenGroup"/>/… – without it no
    /// access decision is ever made and every chat ends up in the approval flow. A chat that stays
    /// on this form (unknown or denied) is therefore re-evaluated on each message: unknown chats may
    /// ask again until an admin decided, denied chats stay unanswered, and a chat that was released
    /// in the meantime is routed to its form.
    /// </summary>
    public override async Task Load(MessageResult message)
    {
        if (FormGuards.IsButtonOrCommand(message))
            return;

        // Callback queries can arrive without a message; the splitter reads Chat.Type.
        if (message.Message?.Chat is null)
            return;

        await base.Load(message);
    }

    /// <summary>Admins can answer an approval question even while their session is still here.</summary>
    public override async Task Action(MessageResult message)
    {
        if (message.Handled)
            return;

        await ApprovalCallbacks.TryHandleAsync(message, _approval);
    }

    // ------------------------------------------------------------------ routing

    private async Task<bool> RouteAsync(MessageResult e, string kind)
    {
        var chatId = TelegramChat.ChatIdOf(e);
        var access = _policy.Decide(chatId);

        // Names are not kept in the settings file, so they are learned again from each message.
        if (e.Message?.Chat is not null)
            _registry.Note(Describe(e.Message));

        switch (access)
        {
            case ChatAccessPolicy.Access.AdminChat:
                LogOnce(chatId, () => _log.LogInformation(
                    "Admin session opened: {ChatId} ({Title})", chatId, SafeChatTitle()));
                await this.NavigateTo<AdminForm>();
                return true;

            case ChatAccessPolicy.Access.AllowedGroup:
            case ChatAccessPolicy.Access.ApprovedChat:
                _log.LogInformation("{Kind} session opened: {ChatId} ({Title})", kind, chatId, SafeChatTitle());
                if (chatId > 0)
                    await this.NavigateTo<PrivateWatchForm>();
                else
                    await this.NavigateTo<GroupWatchForm>();
                return true;

            case ChatAccessPolicy.Access.DeniedChat:
                LogOnce(chatId, () => _log.LogInformation(
                    "Ignoring chat {ChatId} ({Title}) – declined by an admin.", chatId, SafeChatTitle()));
                return true;

            default:
                // UnknownChat / NotConfigured / Unknown: the approval flow decides.
                await RequestApprovalAsync(e.Message);
                return true;
        }
    }

    // ------------------------------------------------------------------ approval flow

    /// <summary>
    /// SA-04: asks the admins whether this chat may use the bot. With
    /// <c>Telegram:ApprovalEnabled = false</c> the message is dropped without any answer.
    /// </summary>
    private async Task RequestApprovalAsync(Message? message)
    {
        var chat = message?.Chat;
        if (chat is null || chat.Id == 0)
            return;

        if (!_approval.IsEnabled)
        {
            LogOnce(chat.Id, () => _log.LogInformation(
                "Stealth mode: ignoring contact from chat {ChatId} ({Title}) – no approval question.",
                chat.Id, chat.Title ?? chat.Username ?? "?"));
            return;
        }

        // Private chats carry no title, only the first/last name of the person.
        var title = chat.Title
                    ?? string.Join(' ', new[] { chat.FirstName, chat.LastName }
                        .Where(s => !string.IsNullOrWhiteSpace(s)));

        var request = await _approval.RequestAsync(
            chat.Id,
            chat.Type.ToString(),
            title,
            chat.Username ?? message!.From?.Username ?? string.Empty);

        if (request is not null)
            _log.LogInformation("Chat {ChatId} ({Title}) requested access.", chat.Id, request.DisplayName);
    }

    /// <summary>Private chats carry no title, only the first/last name of the person.</summary>
    private static ChatRecord Describe(Message message)
    {
        var chat = message.Chat!;
        var title = chat.Title
                    ?? string.Join(' ', new[] { chat.FirstName, chat.LastName }
                        .Where(s => !string.IsNullOrWhiteSpace(s)));

        return new ChatRecord(
            chat.Id,
            chat.Type.ToString(),
            title,
            chat.Username ?? message.From?.Username ?? string.Empty,
            DateTime.UtcNow);
    }

    private static void LogOnce(long chatId, Action log)
    {
        if (_loggedChats.TryAdd(chatId, 0))
            log();
    }

    /// <summary>The title is only readable once the session is already attached to the chat.</summary>
    private string SafeChatTitle()
    {
        try
        {
            return Device?.GetChatTitle() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }
}
