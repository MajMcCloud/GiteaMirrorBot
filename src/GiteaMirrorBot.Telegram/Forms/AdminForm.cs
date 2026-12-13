using GiteaMirrorBot.Telegram.Chats;
using GiteaMirrorBot.Telegram.Mirroring;
using TelegramBotBase.Base;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Telegram.Forms;

/// <summary>
/// SA-05 – session form of a chat listed in <c>Telegram:AdminChatIds</c>. Admins receive the
/// approval questions (SA-04) and may use the bot themselves like any other active chat.
/// </summary>
public class AdminForm : FormBase
{
    private readonly LinkWatcher _watcher;
    private readonly ChatApprovalService _approval;

    public AdminForm(LinkWatcher watcher, ChatApprovalService approval)
    {
        _watcher = watcher;
        _approval = approval;
    }

    public override async Task Load(MessageResult message)
    {
        if (FormGuards.IsButtonOrCommand(message))
            return;

        await _watcher.ScanAsync(message.Message);
    }

    public override async Task Action(MessageResult message)
    {
        if (message.Handled)
            return;

        // The approve/deny buttons win over the backup buttons.
        if (await ApprovalCallbacks.TryHandleAsync(message, _approval))
            return;

        var reply = await _watcher.HandleCallbackAsync(message.RawData, TelegramChat.ChatIdOf(message));
        if (!reply.Handled)
            return;

        message.Handled = true;
        await message.ConfirmAction(reply.AlertText, showAlert: reply.ShowAlert);
    }
}
