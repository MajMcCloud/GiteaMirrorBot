using GiteaMirrorBot.Configuration;
using GiteaMirrorBot.Services;
using GiteaMirrorBot.Telegram;
using Telegram.Bot.Types.Enums;
using TelegramBotBase.Base;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Forms;

/// <summary>Short usage description for private chats – sent once when the form opens.</summary>
public class HelpForm : FormBase
{
    public HelpForm()
    {
        Opened += async (_, _) => await Device.Send(BuildText(BotServices.Current.Settings), parseMode: ParseMode.Html);
    }

    /// <summary>
    /// The help text. Also used by the /help command (SA-09), which is why it lives here as a
    /// single source. The instance name makes it clear which bot answered.
    /// </summary>
    public static string BuildText(AppSettings settings)
    {
        var instance = Html.Escape(settings.Instance.Name);

        return
            $"<b>{instance}</b>" + Environment.NewLine +
            "Post a GitHub link in the group, for example:" + Environment.NewLine +
            "• https://github.com/owner/repo → backs up the repository" + Environment.NewLine +
            "• https://github.com/owner → backs up the organization" + Environment.NewLine +
            Environment.NewLine +
            "The bot then asks via a button whether the backup should be queued through Gitea." + Environment.NewLine +
            Environment.NewLine +
            $"Group: <code>{settings.Telegram.GroupId}</code>" + Environment.NewLine +
            $"Gitea: <code>{Html.Escape(settings.Gitea.BaseUrl)}</code>" + Environment.NewLine +
            Environment.NewLine +
            "Commands: /status – bot status, /chats – released chats, /pending – open questions";
    }
}
