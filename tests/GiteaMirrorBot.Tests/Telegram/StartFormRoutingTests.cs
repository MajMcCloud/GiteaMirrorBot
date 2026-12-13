using GiteaMirrorBot.Telegram.Forms;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TelegramBotBase.Base;
using Xunit;

namespace GiteaMirrorBot.Tests;

/// <summary>
/// SA-05 – the routing entry point. TelegramBotBase calls <c>Load</c> for every message of a context
/// and <c>SplitterForm.Load</c> is the only place that dispatches to Open/OpenGroup/… A StartForm
/// that swallows the message therefore never consults the allowlist and sends every chat – including
/// released and declined ones – into the approval flow. These tests pin that wiring down.
/// </summary>
public class StartFormRoutingTests
{
    private const long AdminChat = 555000111;
    private const long ReleasedChat = 777000333;
    private const long DeclinedChat = 888000444;
    private const long UnknownChat = 999000555;

    private static MessageResult LinkMessage(long chatId)
        => new(new Update
        {
            Message = new Message
            {
                Chat = new Chat { Id = chatId, Type = ChatType.Private },
                Text = "https://github.com/owner/repo"
            }
        });

    [Fact]
    public async Task A_Released_Chat_Is_Routed_Instead_Of_Asked_For_Approval()
    {
        using var harness = new BotContainer(allowed: [ReleasedChat], denied: []);

        await harness.Create<StartForm>().Load(LinkMessage(ReleasedChat));

        // The chat is in Telegram:AllowedChatIds, so the access decision has to be made – the
        // approval question would mean the allowlist was never read.
        Assert.Equal(0, harness.Approvals.Count);
    }

    [Fact]
    public async Task A_Declined_Chat_Is_Never_Asked_Again()
    {
        using var harness = new BotContainer(allowed: [], denied: [DeclinedChat]);

        await harness.Create<StartForm>().Load(LinkMessage(DeclinedChat));

        Assert.Equal(0, harness.Approvals.Count);
    }

    [Fact]
    public async Task An_Unknown_Chat_Asks_The_Admins()
    {
        using var harness = new BotContainer(allowed: [], denied: []);

        await harness.Create<StartForm>().Load(LinkMessage(UnknownChat));

        Assert.Equal(1, harness.Approvals.Count);
        Assert.Equal(UnknownChat, harness.Approvals.Open().Single().ChatId);
    }

    [Fact]
    public async Task A_Callback_Question_Stays_Out_Of_The_Routing()
    {
        using var harness = new BotContainer(allowed: [], denied: []);

        var callback = new MessageResult(new Update
        {
            CallbackQuery = new CallbackQuery
            {
                Id = "1",
                From = new User { Id = ReleasedChat, IsBot = false, FirstName = "Floh" },
                Message = new Message { Chat = new Chat { Id = ReleasedChat, Type = ChatType.Private } },
                Data = "some:callback"
            }
        });

        await harness.Create<StartForm>().Load(callback);

        Assert.Equal(0, harness.Approvals.Count);
    }
}
