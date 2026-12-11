using Telegram.Bot.Types;
using TelegramBotBase.Base;

namespace GiteaMirrorBot.Telegram;

/// <summary>
/// Reads chat and forum topic ids out of incoming Telegram updates. The access decisions in the
/// Core project only work with these ids, so they never see a Telegram type.
/// </summary>
public static class TelegramChat
{
    /// <summary>Chat id of an incoming message, 0 when it cannot be determined.</summary>
    public static long ChatIdOf(Message? message) => message?.Chat?.Id ?? 0;

    /// <summary>
    /// Chat id of an incoming message or callback. TelegramBotBase keeps one session per
    /// chat via <c>DeviceId</c>; the associated Message is only set when the buttons
    /// message is known.
    /// </summary>
    public static long ChatIdOf(MessageResult message)
    {
        var fromMessage = message.Message?.Chat?.Id ?? 0;
        return fromMessage != 0 ? fromMessage : message.DeviceId;
    }

    /// <summary>Forum topic of an incoming message (null when no forum / General topic).</summary>
    public static int? ThreadIdOf(Message message)
        => message.MessageThreadId is > 0 ? message.MessageThreadId : null;
}
