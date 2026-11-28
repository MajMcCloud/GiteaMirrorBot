using GiteaMirrorBot.Services;
using GiteaMirrorBot.Telegram;
using TelegramBotBase.Base;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Forms;

/// <summary>
/// SA-05 – session form of a chat listed in <c>Telegram:AdminChatIds</c>. Admins receive the
/// approval questions (SA-04) and may use the bot themselves like any other active chat.
/// </summary>
public class AdminForm : FormBase
{
    private readonly BotServices _services = BotServices.Current;

    public override async Task Load(MessageResult message)
    {
        if (FormGuards.IsButtonOrCommand(message))
            return;

        await _services.Watcher.ScanAsync(message.Message);
    }

    public override async Task Action(MessageResult message)
    {
        if (message.Handled)
            return;

        // The approve/deny buttons win over the backup buttons.
        if (await ApprovalCallbacks.TryHandleAsync(message))
            return;

        var reply = await _services.Watcher.HandleCallbackAsync(message.RawData, ChatGuard.ChatIdOf(message));
        if (!reply.Handled)
            return;

        message.Handled = true;
        await message.ConfirmAction(reply.AlertText, showAlert: reply.ShowAlert);
    }
}
