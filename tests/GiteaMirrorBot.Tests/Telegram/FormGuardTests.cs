using GiteaMirrorBot.Telegram.Forms;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using TelegramBotBase.Base;
using Xunit;

namespace GiteaMirrorBot.Tests;

/// <summary>
/// Every form shares one entry guard. TelegramBotBase hands <b>all</b> updates to <c>Load</c> (and to
/// <c>GroupForm.OnMessage</c>), and <see cref="MessageResult.Command"/> is simply the message text –
/// it is not empty for an ordinary message. A guard that only checks <c>Command</c> therefore drops
/// every link the bot should watch, which is exactly what happened in approved private chats.
/// </summary>
public class FormGuardTests
{
    private const long PrivateChat = 777000333;

    private static MessageResult TextMessage(string text, long chatId = PrivateChat, bool isCommand = false)
    {
        var message = new Message
        {
            Chat = new Chat { Id = chatId, Type = ChatType.Private },
            From = new User { Id = 4242, FirstName = "Floh", IsBot = false },
            Text = text
        };

        if (isCommand)
        {
            message.Entities =
            [
                new MessageEntity
                {
                    Type = MessageEntityType.BotCommand,
                    Offset = 0,
                    Length = text.Split(' ')[0].Length
                }
            ];
        }

        return new MessageResult(new Update { Message = message });
    }

    private static MessageResult ButtonPress()
        => new(new Update
        {
            CallbackQuery = new CallbackQuery
            {
                Id = "1",
                From = new User { Id = PrivateChat, FirstName = "Floh", IsBot = false },
                Message = new Message { Chat = new Chat { Id = PrivateChat, Type = ChatType.Private } },
                Data = "confirm:abc123"
            }
        });

    [Fact]
    public void A_Plain_Message_Is_Handed_To_The_Form()
        => Assert.False(FormGuards.IsButtonOrCommand(TextMessage("https://github.com/owner/repo")));

    [Fact]
    public void A_Bot_Command_Is_Left_To_The_Command_Handler()
        => Assert.True(FormGuards.IsButtonOrCommand(TextMessage("/help", isCommand: true)));

    [Fact]
    public void A_Button_Press_Is_Left_To_Action()
        => Assert.True(FormGuards.IsButtonOrCommand(ButtonPress()));

    [Fact]
    public async Task A_Released_Private_Chat_Is_Scanned_For_Links()
    {
        using var bot = new BotContainer(allowed: [PrivateChat], denied: []);

        var message = TextMessage("https://github.com/owner/repo");

        // The question is registered before it is sent, and tests have no bot attached.
        await Assert.ThrowsAsync<InvalidOperationException>(() => bot.Create<PrivateWatchForm>().Load(message));

        Assert.Equal(1, bot.Questions.Count);
    }

    [Fact]
    public async Task A_Command_In_A_Group_Is_Not_Scanned()
    {
        using var bot = new BotContainer(allowed: [PrivateChat], denied: []);

        await bot.Create<GroupWatchForm>().OnMessage(TextMessage("/start https://github.com/owner/repo", isCommand: true));

        Assert.Equal(0, bot.Questions.Count);
    }
}
