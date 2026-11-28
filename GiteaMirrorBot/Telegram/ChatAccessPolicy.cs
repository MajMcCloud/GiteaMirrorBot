using GiteaMirrorBot.Configuration;
using GiteaMirrorBot.Services;
using Telegram.Bot.Types;

namespace GiteaMirrorBot.Telegram;

/// <summary>
/// SA-03 – decides whether the bot may act in a chat. Layers on top of <see cref="ChatGuard"/>:
/// the configured group is still the primary chat, but admin chats and chats that were released
/// through the approval flow are active as well.
/// </summary>
public sealed class ChatAccessPolicy
{
    public enum Access
    {
        /// <summary>The chat from <c>Telegram:GroupId</c>.</summary>
        AllowedGroup,

        /// <summary>A private chat listed in <c>Telegram:AdminChatIds</c>.</summary>
        AdminChat,

        /// <summary>A chat that an admin released through the approval flow.</summary>
        ApprovedChat,

        /// <summary>A chat an admin explicitly declined.</summary>
        DeniedChat,

        /// <summary>Unknown chat – the approval flow decides what happens.</summary>
        UnknownChat,

        /// <summary>Nothing is configured at all; the bot does nothing anywhere.</summary>
        NotConfigured,

        /// <summary>Chat id could not be determined.</summary>
        Unknown
    }

    private readonly AppSettings _settings;
    private readonly ChatRegistry _registry;

    public ChatAccessPolicy(AppSettings settings, ChatRegistry registry)
    {
        _settings = settings;
        _registry = registry;
    }

    public Access Decide(long chatId)
    {
        if (chatId == 0)
            return Access.Unknown;

        if (IsAdmin(chatId))
            return Access.AdminChat;

        if (_registry.IsApproved(chatId))
            return Access.ApprovedChat;

        if (ChatGuard.IsAllowed(chatId, _settings.Telegram.GroupId))
            return Access.AllowedGroup;

        if (_registry.IsDenied(chatId))
            return Access.DeniedChat;

        return _settings.Telegram.GroupId == 0 && _settings.Telegram.AdminChatIds.Count == 0
            ? Access.NotConfigured
            : Access.UnknownChat;
    }

    public Access Decide(Message? message) => Decide(message?.Chat?.Id ?? 0);

    /// <summary>True when the bot may work in this chat.</summary>
    public bool IsAllowed(long chatId)
        => Decide(chatId) is Access.AllowedGroup or Access.AdminChat or Access.ApprovedChat;

    public bool IsAdmin(long chatId)
        => _settings.Telegram.AdminChatIds.Contains(chatId);

    /// <summary>Human-readable hint for log entries and answers.</summary>
    public static string Describe(Access access) => access switch
    {
        Access.AllowedGroup => "the configured group",
        Access.AdminChat => "an admin chat",
        Access.ApprovedChat => "an approved chat",
        Access.DeniedChat => "a chat declined by an admin",
        Access.UnknownChat => "an unknown chat",
        Access.NotConfigured => "neither Telegram:GroupId nor Telegram:AdminChatIds are configured",
        _ => "chat id could not be determined"
    };
}
