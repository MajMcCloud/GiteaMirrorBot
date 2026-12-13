using GiteaMirrorBot.Core.Gitea;
using GiteaMirrorBot.Telegram.Notifications;
using Xunit;

namespace GiteaMirrorBot.Tests;

public class NotificationRouterFormatTests
{
    [Fact]
    public void Format_Contains_Title_Message_Type_And_Time()
    {
        var n = new GiteaNotification
        {
            Title = "Sync completed",
            Message = "Repo a/b has been backed up.",
            Type = "repository",
            Timestamp = new DateTime(2024, 5, 1, 12, 0, 0, DateTimeKind.Utc)
        };

        var text = NotificationRouter.Format(n);

        Assert.Contains("<b>Sync completed</b>", text);
        Assert.Contains("Repo a/b has been backed up.", text);
        Assert.Contains("repository", text);
        Assert.Contains("2024", text);
    }

    [Fact]
    public void Format_Strips_Html()
    {
        var n = new GiteaNotification { Title = "<script>x</script>", Message = "a < b" };

        var text = NotificationRouter.Format(n);

        Assert.DoesNotContain("<script>", text);
        Assert.Contains("&lt;script&gt;", text);
        Assert.Contains("a &lt; b", text);
    }
}
