using GiteaMirrorBot.Setup;
using Xunit;

namespace GiteaMirrorBot.Tests;

/// <summary>
/// SA-09 – a configuration can be complete on paper and still unusable: a token Telegram rejects
/// must lead to the assistant (or a clear failure), never to a bot that silently cannot poll.
/// </summary>
public class StartupDecisionTests
{
    [Theory]
    [InlineData(true, false, true, StartupAction.Start)]
    [InlineData(true, false, false, StartupAction.Start)]
    [InlineData(true, true, true, StartupAction.RunSetup)]
    [InlineData(true, true, false, StartupAction.Fail)]
    [InlineData(false, false, true, StartupAction.RunSetup)]
    [InlineData(false, false, false, StartupAction.Fail)]
    public void Without_A_Switch(bool complete, bool tokenRejected, bool interactive, StartupAction expected)
        => Assert.Equal(expected, StartupDecision.Decide([], complete, tokenRejected, interactive));

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Setup_Switch_Always_Runs_The_Assistant(bool complete, bool interactive)
        => Assert.Equal(StartupAction.RunSetup, StartupDecision.Decide(["--setup"], complete, tokenRejected: false, interactive));

    [Fact]
    public void No_Setup_Switch_Fails_Instead_Of_Asking_About_A_Rejected_Token()
        => Assert.Equal(StartupAction.Fail, StartupDecision.Decide(["--no-setup"], true, tokenRejected: true, interactive: true));

    [Fact]
    public void No_Setup_Switch_Still_Starts_A_Working_Configuration()
        => Assert.Equal(StartupAction.Start, StartupDecision.Decide(["--NO-SETUP"], true, tokenRejected: false, interactive: true));
}
