using TelegramBotBase.Base;
using TelegramBotBase.Form;

namespace GiteaMirrorBot.Telegram.Discovery;

/// <summary>
/// SA-07 – the start form of the listening discovery bot. It does nothing but hand every message
/// to <see cref="ChatDiscovery"/>; nothing is ever answered.
/// </summary>
public class DiscoveryForm : SplitterForm
{
    private readonly ChatDiscovery _discovery;

    public DiscoveryForm(ChatDiscovery discovery) => _discovery = discovery;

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

    private void Capture(MessageResult e) => _discovery.Capture(e.Message);
}
