using System.Collections.Concurrent;

namespace GiteaMirrorBot.Core.Chats;

/// <summary>
/// One open question "may this chat use the bot?". The question is posted into every admin chat,
/// so the store keeps the message id per admin chat – that way every copy can be updated once
/// somebody decided.
/// </summary>
public sealed class ChatApprovalRequest
{
    public required string Id { get; init; }
    public required long ChatId { get; init; }
    public string ChatType { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Username { get; init; } = string.Empty;
    public DateTime CreatedUtc { get; } = DateTime.UtcNow;

    /// <summary>Admin chat id -> message id of the question in that chat.</summary>
    public Dictionary<long, int> QuestionMessageIds { get; } = [];

    /// <summary>Admin chat that answered, null while the question is open.</summary>
    public long? DecidedBy { get; set; }

    public string DisplayName
        => !string.IsNullOrWhiteSpace(Title) ? Title
         : !string.IsNullOrWhiteSpace(Username) ? "@" + Username
         : ChatId.ToString();
}

/// <summary>
/// SA-04 – in-memory book of open approval questions. Only one question per chat is open at a
/// time, otherwise an impatient user would flood every admin chat.
/// </summary>
public sealed class ChatApprovalStore
{
    private readonly ConcurrentDictionary<string, ChatApprovalRequest> _items = new(StringComparer.OrdinalIgnoreCase);

    public int Count => _items.Count;

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];

    public ChatApprovalRequest Add(ChatApprovalRequest request)
    {
        _items[request.Id] = request;
        return request;
    }

    public ChatApprovalRequest? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return _items.TryGetValue(id, out var item) ? item : null;
    }

    public ChatApprovalRequest? Remove(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;

        return _items.TryRemove(id, out var item) ? item : null;
    }

    /// <summary>The open question for this chat, if any.</summary>
    public ChatApprovalRequest? ForChat(long chatId)
        => _items.Values.FirstOrDefault(r => r.ChatId == chatId);

    public IReadOnlyList<ChatApprovalRequest> Open()
        => _items.Values.OrderBy(r => r.CreatedUtc).ToList();

    /// <summary>Drops questions nobody answered (they can be asked again afterwards).</summary>
    public int Prune(TimeSpan maxAge)
    {
        var cutoff = DateTime.UtcNow - maxAge;
        var removed = 0;

        foreach (var kv in _items.ToArray())
        {
            if (kv.Value.CreatedUtc >= cutoff)
                continue;

            if (_items.TryRemove(kv.Key, out _))
                removed++;
        }

        return removed;
    }
}
