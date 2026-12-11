using GiteaMirrorBot.Telegram.Discovery;
using Microsoft.Extensions.DependencyInjection;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TelegramBotBase.Base;
using TelegramBotBase.Factories;
using Xunit;

namespace GiteaMirrorBot.Tests;

/// <summary>
/// The discovery bot of the setup assistant: its form is created by TelegramBotBase and receives
/// the recorder through the container instead of a static instance.
/// </summary>
public class ChatDiscoveryTests
{
    private const int Code = 4711;
    private const long Group = -1001234567890;

    private static MessageResult GroupMessage(string text, long chatId = Group, int? threadId = null)
        => new(new Update
        {
            Message = new Message
            {
                Chat = new Chat { Id = chatId, Type = ChatType.Supergroup, Title = "Team" },
                From = new User { Id = 4242, FirstName = "Floh", IsBot = false },
                Text = text,
                MessageThreadId = threadId
            }
        });

    [Fact]
    public async Task The_Form_Hands_Every_Message_To_Its_Discovery()
    {
        var discovery = new ChatDiscovery("token", Code);

        await new DiscoveryForm(discovery).Load(GroupMessage("hello"));

        var chat = Assert.Single(discovery.Chats);
        Assert.Equal(Group, chat.ChatId);
        Assert.Equal("Team", chat.Title);
        Assert.False(chat.CodeMatched);
        Assert.Equal(1, discovery.MessageCount);
    }

    [Fact]
    public async Task The_Setup_Code_Selects_The_Chat_And_Its_Topic()
    {
        var discovery = new ChatDiscovery("token", Code);

        await new DiscoveryForm(discovery).Load(GroupMessage($"code {Code}", threadId: 42));

        var match = discovery.CodeMatch;
        Assert.NotNull(match);
        Assert.Equal(Group, match.ChatId);
        Assert.Equal(42, match.CodeTopic);
    }

    [Fact]
    public async Task Two_Discoveries_Do_Not_Share_Their_Chats()
    {
        var first = new ChatDiscovery("token", Code);
        var second = new ChatDiscovery("token", Code);

        await new DiscoveryForm(first).Load(GroupMessage("hello"));

        Assert.Single(first.Chats);
        Assert.Empty(second.Chats);
    }

    [Fact]
    public async Task The_Framework_Creates_The_Form_With_The_Registered_Discovery()
    {
        var discovery = new ChatDiscovery("token", Code);
        await using var services = new ServiceCollection().AddSingleton(discovery).BuildServiceProvider();

        var form = new ServiceProviderFormFactory(typeof(DiscoveryForm), services).CreateStartForm();

        await Assert.IsType<DiscoveryForm>(form).Load(GroupMessage("hello"));
        Assert.Single(discovery.Chats);
    }
}
