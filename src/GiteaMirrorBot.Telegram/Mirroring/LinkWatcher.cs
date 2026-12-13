using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Core.GitHub;
using GiteaMirrorBot.Core.Gitea;
using GiteaMirrorBot.Core.Mirroring;
using Microsoft.Extensions.Logging;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Telegram.Mirroring;

/// <summary>What a form has to do after a link question callback was processed.</summary>
public sealed record CallbackReply(bool Handled, string? AlertText = null, bool ShowAlert = false);

/// <summary>
/// SA-05 – the GitHub link logic (TA-05/TA-06) pulled out of <see cref="Forms.GroupWatchForm"/>
/// so that every active chat (group, approved private chat, admin chat) is watched by the same code.
/// </summary>
public sealed class LinkWatcher
{
    /// <summary>Callback prefixes. Deliberately short: callback data may be at most 64 bytes.</summary>
    public const string ConfirmPrefix = "giteamirrorbot:ok:";
    public const string CancelPrefix = "giteamirrorbot:no:";

    private readonly TopicSender _sender;
    private readonly PendingRequestStore _store;
    private readonly BackupService _backup;
    private readonly ChatAccessPolicy _policy;
    private readonly AppSettings _settings;
    private readonly ILogger<LinkWatcher> _log;

    public LinkWatcher(
        TopicSender sender,
        PendingRequestStore store,
        BackupService backup,
        ChatAccessPolicy policy,
        AppSettings settings,
        ILogger<LinkWatcher> log)
    {
        _sender = sender;
        _store = store;
        _backup = backup;
        _policy = policy;
        _settings = settings;
        _log = log;
    }

    // ------------------------------------------------------------------ TA-05 / TA-06

    /// <summary>
    /// Looks for GitHub links in an incoming message and asks for confirmation. Messages from
    /// chats the bot may not work in are ignored (stealth by design).
    /// </summary>
    public async Task ScanAsync(Message? message)
    {
        if (message is null)
            return;

        var chatId = TelegramChat.ChatIdOf(message);
        if (!_policy.IsAllowed(chatId))
        {
            _log.LogDebug(
                "Ignored message from chat {ChatId} – {Reason}.",
                chatId, ChatAccessPolicy.Describe(_policy.Decide(chatId)));
            return;
        }

        // Never evaluate our own messages (feedback loop with our own answers).
        if (message.From is null || message.From.IsBot)
            return;

        var links = MessageLinks.Extract(message);
        if (links.Count == 0)
            return;

        var threadId = TelegramChat.ThreadIdOf(message);
        var askedBy = DisplayName(message.From);

        foreach (var link in links)
        {
            if (_store.IsAlreadyAsked(chatId, link.Key))
            {
                _log.LogDebug("Question for {Link} in chat {ChatId} is already open.", link.DisplayName, chatId);
                continue;
            }

            await AskAsync(link, chatId, threadId, message.MessageId, askedBy);
        }
    }

    private async Task AskAsync(GitHubLink link, long chatId, int? threadId, int originMessageId, string askedBy)
    {
        var id = PendingRequestStore.NewId();

        var request = _store.Add(new PendingRequest
        {
            Id = id,
            Link = link,
            ChatId = chatId,
            ThreadId = threadId,
            QuestionMessageId = 0,
            RequestedBy = askedBy
        });

        var text =
            $"<b>Back up this {link.TypeLabel} through Gitea Mirror?</b>" + Environment.NewLine +
            Environment.NewLine +
            $"Detected: <a href=\"{link.CanonicalUrl}\">{Html.Escape(link.DisplayName)}</a>" + Environment.NewLine +
            $"Type: {link.TypeLabel}" + Environment.NewLine +
            $"Gitea Mirror: <code>{EndpointFor(link)}</code>" + Environment.NewLine +
            $"then: <code>{MirrorEndpointFor(link)}</code>" + Environment.NewLine +
            Environment.NewLine +
            "Should the backup be queued?";

        var bf = new ButtonForm();
        bf.AddButtonRow(new ButtonBase(
            link.Kind == LinkKind.Repository ? "Backup repository" : "Backup organization",
            ConfirmPrefix + id));
        bf.AddButtonRow(new ButtonBase("Cancel", CancelPrefix + id));

        var sent = await _sender.SendAsync(
            chatId,
            threadId,
            text,
            (InlineKeyboardMarkup)bf,
            replyTo: originMessageId,
            parseMode: ParseMode.Html,
            silent: true);

        if (sent is not null)
            request.QuestionMessageId = sent.MessageId;

        _log.LogInformation(
            "Asked for confirmation: {Link} ({Kind}) in chat {ChatId} / topic {ThreadId} (message {MessageId})",
            link.DisplayName, link.Kind, chatId, threadId, request.QuestionMessageId);
    }

    // ------------------------------------------------------------------ callback handling

    /// <summary>
    /// Processes a <see cref="ConfirmPrefix"/>/<see cref="CancelPrefix"/> callback. The Gitea job
    /// runs in the background so the message loop stays responsive for the chat.
    /// </summary>
    public async Task<CallbackReply> HandleCallbackAsync(string? raw, long callbackChatId)
    {
        if (string.IsNullOrEmpty(raw))
            return new CallbackReply(false);

        var isConfirm = raw.StartsWith(ConfirmPrefix, StringComparison.Ordinal);
        var isCancel = raw.StartsWith(CancelPrefix, StringComparison.Ordinal);
        if (!isConfirm && !isCancel)
            return new CallbackReply(false);

        var id = raw[(isConfirm ? ConfirmPrefix.Length : CancelPrefix.Length)..];
        var request = _store.Find(id);

        // TA-13: buttons may only work in a chat the bot is active in. A forwarded question
        // message in another chat would otherwise have triggered a backup.
        if (!IsCallbackAllowed(callbackChatId, request?.ChatId))
        {
            _log.LogWarning(
                "Discarded callback \"{Raw}\" from chat {ChatId} – {Reason}.",
                raw, callbackChatId, ChatAccessPolicy.Describe(_policy.Decide(callbackChatId)));

            return new CallbackReply(true, "The bot is not active in this chat.", ShowAlert: true);
        }

        if (request is null)
            return new CallbackReply(true, "This request is no longer open.", ShowAlert: true);

        if (isConfirm)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await _backup.ConfirmAsync(request);
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "Backup failed: {Link}", request.Link.DisplayName);
                }
            });
        }
        else
        {
            try
            {
                await _backup.CancelAsync(request);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Cancel failed: {Link}", request.Link.DisplayName);
            }
        }

        return new CallbackReply(true);
    }

    /// <summary>
    /// A callback is only allowed when it comes from an active chat and – if the request is
    /// still known – was posted exactly where the question message lives.
    /// </summary>
    private bool IsCallbackAllowed(long callbackChatId, long? requestChatId)
    {
        if (!_policy.IsAllowed(callbackChatId))
            return false;

        return requestChatId is null || requestChatId.Value == callbackChatId;
    }

    // ------------------------------------------------------------------ helpers

    private string EndpointFor(GitHubLink link)
        => _settings.Gitea.BaseUrl.TrimEnd('/') + (link.Kind == LinkKind.Repository
            ? GiteaApiClient.RepositoryEndpoint
            : GiteaApiClient.OrganizationEndpoint);

    private static string MirrorEndpointFor(GitHubLink link)
        => link.Kind == LinkKind.Repository
            ? GiteaApiClient.MirrorRepositoryJobEndpoint
            : GiteaApiClient.MirrorOrganizationJobEndpoint;

    private static string DisplayName(User user)
        => string.IsNullOrWhiteSpace(user.FirstName) ? user.Username ?? user.Id.ToString() : user.FirstName;
}
