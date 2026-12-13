namespace GiteaMirrorBot.Setup;

public enum StartupAction
{
    /// <summary>Start the bot and the web host.</summary>
    Start,

    /// <summary>Ask everything with the first-start assistant.</summary>
    RunSetup,

    /// <summary>List what is wrong and exit – nobody is there to ask.</summary>
    Fail
}

/// <summary>
/// SA-09 – what happens at startup. <c>--setup</c> always runs the assistant, <c>--no-setup</c>
/// never. Without a switch the assistant starts as soon as the configuration is incomplete or
/// Telegram rejected the bot token, provided somebody is sitting at a console.
/// </summary>
public static class StartupDecision
{
    public static StartupAction Decide(
        IReadOnlyList<string> args,
        bool configurationComplete,
        bool tokenRejected,
        bool interactive)
    {
        if (args.Contains("--setup", StringComparer.OrdinalIgnoreCase))
            return StartupAction.RunSetup;

        if (configurationComplete && !tokenRejected)
            return StartupAction.Start;

        return interactive && !args.Contains("--no-setup", StringComparer.OrdinalIgnoreCase)
            ? StartupAction.RunSetup
            : StartupAction.Fail;
    }
}
