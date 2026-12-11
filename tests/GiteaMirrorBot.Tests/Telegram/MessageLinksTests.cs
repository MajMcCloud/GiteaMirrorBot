using GiteaMirrorBot.Core.GitHub;
using GiteaMirrorBot.Telegram.Mirroring;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Xunit;

namespace GiteaMirrorBot.Tests;

public class MessageLinksTests
{
    [Fact]
    public void A_Missing_Message_Has_No_Links()
        => Assert.Empty(MessageLinks.Extract(null));

    [Fact]
    public void Links_In_The_Raw_Text_Are_Found_Once_In_Order()
    {
        var message = new Message
        {
            Text = "Have a look at github.com/a/b, https://github.com/c/d/issues/1 and again https://github.com/a/b"
        };

        var links = MessageLinks.Extract(message);

        Assert.Equal(["a/b", "c/d"], links.Select(l => l.DisplayName));
        Assert.All(links, l => Assert.Equal(LinkKind.Repository, l.Kind));
    }

    [Fact]
    public void A_Text_Link_Entity_Comes_First_And_Is_Not_Repeated_By_The_Text()
    {
        var message = new Message
        {
            Text = "docs and github.com/x/y",
            Entities =
            [
                new MessageEntity { Type = MessageEntityType.TextLink, Offset = 0, Length = 4, Url = "https://github.com/owner/repo" },
                new MessageEntity { Type = MessageEntityType.Url, Offset = 9, Length = 14 }
            ]
        };

        var links = MessageLinks.Extract(message);

        Assert.Equal(["owner/repo", "x/y"], links.Select(l => l.DisplayName));
    }

    [Fact]
    public void An_Organization_Link_Is_Detected()
    {
        var links = MessageLinks.Extract(new Message { Text = "https://github.com/majmccloud" });

        var link = Assert.Single(links);
        Assert.Equal(LinkKind.Organization, link.Kind);
        Assert.Equal("majmccloud", link.Owner);
    }

    [Fact]
    public void Other_Hosts_Are_Ignored()
        => Assert.Empty(MessageLinks.Extract(new Message { Text = "https://gitlab.com/owner/repo and https://dev.azure.com/x/y" }));
}
