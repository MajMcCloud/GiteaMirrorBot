using TelegramBotBase.Base;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Telegram.Discovery;

/// <summary>
/// SA-07 – the start form of the listening discovery bot. It does nothing but hand every message
/// to <see cref="ChatDiscovery"/>; nothing is ever answered.
/// </summary>
public class DiscoveryForm : SplitterForm
{
    public override async Task<bool> Open(MessageResult e)
    {
        Capture(e);
        return await Task.FromResult(true);
    }

    public override async Task<bool> OpenGroup(MessageResult e)
    {
        Capture(e);
        return await Task.FromResult(true);
    }

    public override Task<bool> OpenSupergroup(MessageResult e) => OpenGroup(e);

    public override Task<bool> OpenChannel(MessageResult e) => OpenGroup(e);

    public override async Task Load(MessageResult message)
    {
        Capture(message);
        await Task.CompletedTask;
    }

    private static void Capture(MessageResult e) => ChatDiscovery.Current?.Capture(e.Message);
}
