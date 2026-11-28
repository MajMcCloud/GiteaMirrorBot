using System.Collections.Concurrent;
using GiteaMirrorBot.Services;
using GiteaMirrorBot.Telegram;
using Telegram.Bot.Types;
using TelegramBotBase;
using TelegramBotBase.Builder;

namespace GiteaMirrorBot.Setup;

/// <summary>
/// SA-07 – a short-lived second bot instance that only listens. The setup assistant starts it
/// with the token that was just entered, so every chat that writes to the bot in this moment
/// shows up in the console list.
/// </summary>
public sealed class ChatDiscovery
{
    private static ChatDiscovery? _current;

    /// <summary>The forms are created by the framework, so the sink is reachable statically.</summary>
    public static ChatDiscovery? Current => _current;

    private readonly string _token;
    private readonly ConcurrentDictionary<long, DiscoveredChat> _chats = new();
    private BotBase? _bot;

    public ChatDiscovery(string token, int? setupCode = null)
    {
        _token = token;
        Code = setupCode ?? Setup.SetupCode.New();
    }

    /// <summary>The 4-digit code the user should post in the target chat (SA-07b).</summary>
    public int Code { get; }

    public int MessageCount { get; private set; }

    /// <summary>The bot while it is listening – used to send the "setup finished" message.</summary>
    public BotBase? Bot => _bot;

    /// <summary>The chat the 4-digit code was posted in, or null while nobody posted it.</summary>
    public DiscoveredChat? CodeMatch => _chats.Values.FirstOrDefault(c => c.CodeMatched);

    /// <summary>
    /// The freshest record of one chat. The polling loop keeps updating it while the assistant asks
    /// its questions, so a code that arrives late is still visible here.
    /// </summary>
    public DiscoveredChat? Latest(long chatId) => _chats.TryGetValue(chatId, out var chat) ? chat : null;

    public IReadOnlyList<DiscoveredChat> Chats
        => _chats.Values
            .OrderByDescending(c => c.CodeMatched)
            .ThenBy(c => c.ChatId)
            .ToList();

    /// <summary>Raised for every new chat and whenever a known chat says something again.</summary>
    public event Action<DiscoveredChat>? ChatSeen;

    public async Task<ValidationResult> StartAsync()
    {
        var bot = BotBaseBuilder
            .Create()
            .WithAPIKey(_token)
            .DefaultMessageLoop()
            .WithStartForm<DiscoveryForm>()
            .NoProxy(throwPendingUpdates: true)
            .NoCommands()
            .NoSerialization()
            .UseEnglish()
            .UseSingleThread()
            .Build();

        _current = this;
        _bot = bot;

        try
        {
            await bot.Start();
            return ValidationResult.Ok("Listening for incoming chats.");
        }
        catch (Exception ex)
        {
            await StopAsync();
            return ValidationResult.Fail($"The bot could not start polling: {ex.Message}", transient: true);
        }
    }

    public async Task StopAsync()
    {
        if (_bot is null)
            return;

        try
        {
            await _bot.Stop();
        }
        catch
        {
            // A polling loop that is already gone is fine.
        }

        _bot = null;

        if (ReferenceEquals(_current, this))
            _current = null;
    }

    /// <summary>Called by <see cref="DiscoveryForm"/> for every incoming message.</summary>
    internal void Capture(Message? message)
    {
        var chat = message?.Chat;
        if (chat is null || chat.Id == 0)
            return;

        MessageCount++;

        var codeMatched = Setup.SetupCode.IsMatch(message!.Text, Code);
        var threadId = TopicSender.ThreadIdOf(message);

        // Private chats have no title; first/last name or the username stand in for it.
        var title = chat.Title
                    ?? string.Join(' ', new[] { chat.FirstName, chat.LastName }
                        .Where(s => !string.IsNullOrWhiteSpace(s)));

        var record = _chats.AddOrUpdate(
            chat.Id,
            _ => new DiscoveredChat(
                chat.Id,
                chat.Type.ToString(),
                title,
                chat.Username ?? message.From?.Username ?? string.Empty,
                DateTime.UtcNow)
            {
                ThreadId = threadId,
                CodeThreadId = codeMatched ? threadId : null,
                CodeMatched = codeMatched,
                LastSeenUtc = DateTime.UtcNow,
                LastMessage = Trim(message.Text)
            },
            (_, existing) => existing with
            {
                Type = chat.Type.ToString(),
                Title = string.IsNullOrWhiteSpace(existing.Title) ? title : existing.Title,
                Username = string.IsNullOrWhiteSpace(existing.Username)
                    ? chat.Username ?? message.From?.Username ?? string.Empty
                    : existing.Username,
                ThreadId = threadId ?? existing.ThreadId,
                CodeMatched = existing.CodeMatched || codeMatched,
                CodeThreadId = existing.CodeMatched ? existing.CodeThreadId
                             : codeMatched ? threadId
                             : existing.CodeThreadId,
                LastSeenUtc = DateTime.UtcNow,
                LastMessage = Trim(message.Text)
            });

        ChatSeen?.Invoke(record);
    }

    private static string Trim(string? text)
    {
        text = (text ?? string.Empty).Replace('\n', ' ').Trim();
        return text.Length <= 60 ? text : text[..57] + "…";
    }
}
