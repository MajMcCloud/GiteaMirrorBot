namespace GiteaMirrorBot.Setup;

/// <summary>
/// SA-07 – a chat that contacted the bot while the setup assistant was listening.
/// </summary>
public sealed record DiscoveredChat(
    long ChatId,
    string Type,
    string Title,
    string Username,
    DateTime FirstSeenUtc)
{
    /// <summary>Forum topic of the last message – becomes <c>Telegram:TopicId</c>.</summary>
    public int? ThreadId { get; init; }

    /// <summary>True when the 4-digit setup code was posted in this chat.</summary>
    public bool CodeMatched { get; init; }

    public DateTime LastSeenUtc { get; init; }

    public string LastMessage { get; init; } = string.Empty;

    public string DisplayName
        => !string.IsNullOrWhiteSpace(Title) ? Title
         : !string.IsNullOrWhiteSpace(Username) ? "@" + Username
         : ChatId.ToString();

    /// <summary>Groups, supergroups and channels have negative ids, private chats positive.</summary>
    public bool IsPrivate => ChatId > 0;

    public string KindLabel => IsPrivate ? "private" : Type.ToLowerInvariant();
}
