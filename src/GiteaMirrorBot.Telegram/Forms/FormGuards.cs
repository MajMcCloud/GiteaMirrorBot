using TelegramBotBase.Base;

namespace GiteaMirrorBot.Telegram.Forms;

/// <summary>
/// Shared entry guard for every form of this bot.
///
/// TelegramBotBase calls <c>Load</c> (and <c>GroupForm.OnMessage</c>) for <b>every</b> update, so each
/// form has to filter out what is answered elsewhere: inline buttons arrive in <c>Action</c>, and bot
/// commands are handled by the <c>BotCommand</c> handler of <c>BotHostedService</c>. Testing
/// <see cref="MessageResult.Command"/> alone is not enough – it is simply the message text and is
/// therefore never empty for an ordinary message, which would silently switch off the link watcher.
/// </summary>
public static class FormGuards
{
    /// <summary>True for a button press or a real bot command (marked by a command entity).</summary>
    /// <remarks>
    /// Applies to new messages: <see cref="MessageResult.Command"/> reads <c>Update.Message</c> and is
    /// empty for an edited message, so edits are never reported as a command here.
    /// </remarks>
    public static bool IsButtonOrCommand(MessageResult message)
        => message.IsAction || (message.IsBotCommand && !string.IsNullOrEmpty(message.Command));
}
