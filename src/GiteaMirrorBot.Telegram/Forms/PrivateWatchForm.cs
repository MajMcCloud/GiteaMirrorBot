using GiteaMirrorBot.Telegram.Mirroring;
using TelegramBotBase.Base;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Telegram.Forms;

/// <summary>
/// SA-05 – session form of an approved private chat. Behaves like <see cref="GroupWatchForm"/>
/// (links are watched, buttons answered), only without forum topics.
/// </summary>
public class PrivateWatchForm : FormBase
{
    private readonly LinkWatcher _watcher;

    public PrivateWatchForm(LinkWatcher watcher) => _watcher = watcher;

    public override async Task Load(MessageResult message)
    {
        // Button presses go to Action, bot commands to the command handler in BotHostedService.
        // MessageResult.Command is only the message text, so IsBotCommand is what decides.
        if (FormGuards.IsButtonOrCommand(message))
            return;

        await _watcher.ScanAsync(message.Message);
    }

    public override async Task Action(MessageResult message)
    {
        if (message.Handled)
            return;

        var reply = await _watcher.HandleCallbackAsync(message.RawData, TelegramChat.ChatIdOf(message));
        if (!reply.Handled)
            return;

        message.Handled = true;
        await message.ConfirmAction(reply.AlertText, showAlert: reply.ShowAlert);
    }
}
