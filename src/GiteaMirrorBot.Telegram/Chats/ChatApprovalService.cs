using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using Microsoft.Extensions.Logging;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Telegram.Chats;

public enum ApprovalResult
{
    /// <summary>An admin approved or declined the chat.</summary>
    Accepted,

    /// <summary>Somebody else answered first.</summary>
    AlreadyDecided,

    /// <summary>The question timed out or was never open.</summary>
    NotOpen,

    /// <summary>The button was pressed in a chat that is not an admin chat.</summary>
    NotAdmin
}

/// <summary>
/// SA-04 – the approval flow. An unknown chat writes to the bot, every admin chat receives a
/// question with two inline buttons, and the first admin to answer decides. With
/// <c>Telegram:ApprovalEnabled = false</c> nothing happens at all (stealth mode).
/// </summary>
public sealed class ChatApprovalService
{
    /// <summary>Callback prefixes. Short on purpose: callback data is limited to 64 bytes.</summary>
    public const string ApprovePrefix = "chatok:";
    public const string DenyPrefix = "chatno:";

    /// <summary>Questions nobody answers simply disappear; the chat may try again afterwards.</summary>
    public static readonly TimeSpan RequestLifetime = TimeSpan.FromMinutes(30);

    /// <summary>How long a declined chat stays silent before it may ask again.</summary>
    public static readonly TimeSpan DenyCooldown = TimeSpan.FromHours(24);

    private readonly TopicSender _sender;
    private readonly ChatRegistry _registry;
    private readonly ChatApprovalStore _store;
    private readonly AppSettings _settings;
    private readonly ILogger<ChatApprovalService> _log;

    public ChatApprovalService(
        TopicSender sender,
        ChatRegistry registry,
        ChatApprovalStore store,
        AppSettings settings,
        ILogger<ChatApprovalService> log)
    {
        _sender = sender;
        _registry = registry;
        _store = store;
        _settings = settings;
        _log = log;
    }

    /// <summary>Approval only works when it is switched on and at least one admin chat is known.</summary>
    public bool IsEnabled
        => _settings.Telegram.ApprovalEnabled && _settings.Telegram.AdminChatIds.Count > 0;

    /// <summary>
    /// Posts the question into every admin chat. Returns null when a question for this chat is
    /// still open (so a chatty user cannot flood the admins).
    /// </summary>
    public async Task<ChatApprovalRequest?> RequestAsync(
        long chatId,
        string chatType,
        string title,
        string username)
    {
        if (!IsEnabled)
        {
            _log.LogDebug("Stealth mode: ignoring contact from unknown chat {ChatId}.", chatId);
            return null;
        }

        _store.Prune(RequestLifetime);

        if (_store.ForChat(chatId) is not null)
        {
            _log.LogDebug("Chat {ChatId} already has an open approval question.", chatId);
            return null;
        }

        var request = _store.Add(new ChatApprovalRequest
        {
            Id = ChatApprovalStore.NewId(),
            ChatId = chatId,
            ChatType = chatType,
            Title = title,
            Username = username
        });

        var text = BuildQuestion(request);
        var markup = BuildButtons(request.Id);

        foreach (var adminChatId in _settings.Telegram.AdminChatIds)
        {
            try
            {
                var sent = await _sender.SendAsync(adminChatId, null, text, markup, silent: true);
                if (sent is not null)
                    request.QuestionMessageIds[adminChatId] = sent.MessageId;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Approval question could not be sent to admin chat {AdminChatId}.", adminChatId);
            }
        }

        _log.LogInformation(
            "Approval question for chat {ChatId} ({Name}) sent to {Count} admin chat(s).",
            chatId, request.DisplayName, request.QuestionMessageIds.Count);

        return request;
    }

    /// <summary>
    /// Handles a pressed approve/deny button. The first admin chat that answers wins; every other
    /// copy of the question is updated so nobody else clicks.
    /// </summary>
    public async Task<ApprovalResult> HandleCallbackAsync(string callbackData, long callbackChatId)
    {
        var isApprove = callbackData.StartsWith(ApprovePrefix, StringComparison.Ordinal);
        var isDeny = !isApprove && callbackData.StartsWith(DenyPrefix, StringComparison.Ordinal);
        if (!isApprove && !isDeny)
            return ApprovalResult.NotOpen;

        var id = callbackData[(isApprove ? ApprovePrefix.Length : DenyPrefix.Length)..];
        var request = _store.Find(id);

        if (request is null)
            return ApprovalResult.NotOpen;

        if (!IsAdmin(callbackChatId))
            return ApprovalResult.NotAdmin;

        if (request.DecidedBy is not null)
            return ApprovalResult.AlreadyDecided;

        request.DecidedBy = callbackChatId;
        _store.Remove(id);

        var record = new ChatRecord(
            request.ChatId,
            request.ChatType,
            request.Title,
            request.Username,
            DateTime.UtcNow);

        if (isApprove)
        {
            _registry.Approve(record);
            await AnnounceAsync(request);
        }
        else
        {
            _registry.Deny(record);
        }

        await UpdateQuestionsAsync(request, isApprove);

        _log.LogInformation(
            "Chat {ChatId} ({Name}) {Decision} by admin chat {AdminChatId}.",
            request.ChatId, request.DisplayName, isApprove ? "approved" : "declined", callbackChatId);

        return ApprovalResult.Accepted;
    }

    /// <summary>
    /// The short hello a newly released chat receives – the only moment an unknown chat notices
    /// that something happened (agreed in the plan: no answer while a question is open).
    /// </summary>
    public async Task AnnounceAsync(ChatApprovalRequest request)
    {
        var text =
            $"<b>Approved</b>" + Environment.NewLine +
            Environment.NewLine +
            $"An administrator released this chat for <b>{Html.Escape(_settings.Instance.Name)}</b>." + Environment.NewLine +
            "You can send GitHub links to the bot now.";

        try
        {
            await _sender.SendAsync(request.ChatId, null, text, parseMode: ParseMode.Html, silent: true);
        }
        catch (Exception ex)
        {
            // The chat may have blocked the bot in the meantime – the approval itself stands.
            _log.LogWarning(ex, "Welcome message could not be sent to chat {ChatId}.", request.ChatId);
        }
    }

    public bool IsAdmin(long chatId) => _settings.Telegram.AdminChatIds.Contains(chatId);

    public IReadOnlyList<ChatApprovalRequest> Open() => _store.Open();

    /// <summary>Drops the questions nobody answered.</summary>
    public int PruneExpired() => _store.Prune(RequestLifetime);

    // ------------------------------------------------------------------ message building

    private string BuildQuestion(ChatApprovalRequest request)
    {
        var instance = Html.Escape(_settings.Instance.Name);

        return
            $"<b>A new chat wants to use the bot {instance}</b>" + Environment.NewLine +
            Environment.NewLine +
            $"Chat: <b>{Html.Escape(request.DisplayName)}</b>" + Environment.NewLine +
            $"Type: {Html.Escape(request.ChatType)}" + Environment.NewLine +
            $"Chat id: <code>{request.ChatId}</code>" + Environment.NewLine +
            $"Asked at: {request.CreatedUtc.ToLocalTime():HH:mm} (local)" + Environment.NewLine +
            Environment.NewLine +
            "May this chat use the bot?";
    }

    private static InlineKeyboardMarkup BuildButtons(string id)
    {
        var bf = new ButtonForm();
        bf.AddButtonRow(new ButtonBase("Approve", ApprovePrefix + id));
        bf.AddButtonRow(new ButtonBase("Deny", DenyPrefix + id));
        return (InlineKeyboardMarkup)bf;
    }

    private async Task UpdateQuestionsAsync(ChatApprovalRequest request, bool approved)
    {
        var decidedBy = request.DecidedBy?.ToString() ?? "?";
        var text =
            (approved ? "✅ " : "⛔ ") +
            $"<b>{Html.Escape(request.DisplayName)}</b> was " +
            (approved ? "approved" : "denied") +
            $" (by admin chat <code>{decidedBy}</code>).";

        foreach (var (adminChatId, messageId) in request.QuestionMessageIds)
        {
            // Buttons are dropped by the edit, so the question cannot be answered twice.
            await _sender.EditAsync(adminChatId, messageId, text);
        }
    }
}
