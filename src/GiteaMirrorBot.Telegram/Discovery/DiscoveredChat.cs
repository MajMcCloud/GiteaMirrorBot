namespace GiteaMirrorBot.Telegram.Discovery;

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

    /// <summary>
    /// Topic the 4-digit setup code was posted in. Null for a normal group or the General topic,
    /// which both mean topic id 0.
    /// </summary>
    public int? CodeThreadId { get; init; }

    /// <summary>True when the 4-digit setup code was posted in this chat.</summary>
    public bool CodeMatched { get; init; }

    /// <summary>Topic the code selects: the forum topic of the code message, otherwise 0.</summary>
    public int CodeTopic => CodeMatched ? CodeThreadId ?? 0 : ThreadId ?? 0;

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
