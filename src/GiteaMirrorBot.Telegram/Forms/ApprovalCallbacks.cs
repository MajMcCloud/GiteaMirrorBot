using GiteaMirrorBot.Telegram.Chats;
using TelegramBotBase.Base;

namespace GiteaMirrorBot.Telegram.Forms;

/// <summary>
/// SA-04 – the approve/deny buttons live in admin chats. A session can still be sitting on
/// <see cref="StartForm"/> when an admin answers (for example after a restart), which is why
/// both <see cref="StartForm"/> and <see cref="AdminForm"/> route these callbacks here.
/// </summary>
internal static class ApprovalCallbacks
{
    public static bool IsApprovalCallback(string? raw)
        => !string.IsNullOrEmpty(raw)
           && (raw.StartsWith(ChatApprovalService.ApprovePrefix, StringComparison.Ordinal)
               || raw.StartsWith(ChatApprovalService.DenyPrefix, StringComparison.Ordinal));

    /// <summary>True when <paramref name="message"/> was an approval button press.</summary>
    public static async Task<bool> TryHandleAsync(MessageResult message, ChatApprovalService approval)
    {
        var raw = message.RawData;
        if (!IsApprovalCallback(raw))
            return false;

        message.Handled = true;

        var approved = raw!.StartsWith(ChatApprovalService.ApprovePrefix, StringComparison.Ordinal);
        var result = await approval.HandleCallbackAsync(raw, TelegramChat.ChatIdOf(message));

        var toast = result switch
        {
            ApprovalResult.Accepted => approved ? "Chat approved." : "Chat denied.",
            ApprovalResult.AlreadyDecided => "This chat was already decided.",
            ApprovalResult.NotOpen => "This request is no longer open.",
            ApprovalResult.NotAdmin => "Only admin chats can decide this.",
            _ => null
        };

        await message.ConfirmAction(toast, showAlert: result == ApprovalResult.NotAdmin);
        return true;
    }
}
