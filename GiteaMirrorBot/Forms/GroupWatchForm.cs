using GiteaMirrorBot.Services;
using GiteaMirrorBot.Telegram;
using TelegramBotBase.Base;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Forms;

/// <summary>
/// Session form of an active group: every message is scanned for GitHub links (TA-04/TA-05) and
/// the inline buttons answer the resulting question (TA-06). The logic itself lives in
/// <see cref="LinkWatcher"/> so that approved private chats behave exactly the same.
/// </summary>
public class GroupWatchForm : GroupForm
{
    /// <summary>Kept for the callback length test; the real constants live in <see cref="LinkWatcher"/>.</summary>
    public const string ConfirmPrefix = LinkWatcher.ConfirmPrefix;
    public const string CancelPrefix = LinkWatcher.CancelPrefix;

    private readonly BotServices _services = BotServices.Current;

    public override async Task OnMessage(MessageResult e)
    {
        // GroupForm forwards every update here, so commands have to be filtered out as well.
        if (FormGuards.IsButtonOrCommand(e))
            return;

        await _services.Watcher.ScanAsync(e.Message);
    }

    public override async Task OnMessageEdit(MessageResult e)
    {
        // Also evaluate links added afterwards (deduplicated via PendingRequestStore). An edit is
        // never a button press and MessageResult.Command is empty for edits, so nothing is filtered here.
        await _services.Watcher.ScanAsync(e.Message);
    }

    public override async Task Action(MessageResult message)
    {
        if (message.Handled)
            return;

        // Answer ConfirmAction exactly once – otherwise Telegram reports "query already answered".
        var reply = await _services.Watcher.HandleCallbackAsync(message.RawData, ChatGuard.ChatIdOf(message));
        if (!reply.Handled)
            return;

        message.Handled = true;
        await message.ConfirmAction(reply.AlertText, showAlert: reply.ShowAlert);
    }
}
