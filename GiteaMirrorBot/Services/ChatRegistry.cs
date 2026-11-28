using System.Text.Json;
using System.Text.Json.Nodes;
using GiteaMirrorBot.Configuration;
using GiteaMirrorBot.Setup;
using Microsoft.Extensions.Logging;

namespace GiteaMirrorBot.Services;

/// <summary>A chat the bot is allowed (or forbidden) to work in.</summary>
public sealed record ChatRecord(
    long ChatId,
    string Type,
    string Title,
    string Username,
    DateTime SinceUtc)
{
    /// <summary>Best human label available for this chat.</summary>
    public string DisplayName
        => !string.IsNullOrWhiteSpace(Title) ? Title
         : !string.IsNullOrWhiteSpace(Username) ? "@" + Username
         : ChatId.ToString();

    public bool IsPrivate => ChatId > 0;
}

/// <summary>
/// SA-03 – allowlist and denylist of chats. Both live in the local settings file as plain id
/// arrays (<c>Telegram:AllowedChatIds</c> / <c>Telegram:DeniedChatIds</c>) – the very file the
/// setup assistant writes – so there is one place to look at and edit and an approval survives a
/// restart. Ids that come from the environment are merged in but cannot be removed from here.
/// </summary>
public sealed class ChatRegistry
{
    private readonly Lock _gate = new();
    private readonly string _path;
    private readonly AppSettings _settings;
    private readonly ILogger<ChatRegistry> _log;

    private readonly Dictionary<long, ChatRecord> _approved = [];
    private readonly Dictionary<long, ChatRecord> _denied = [];
    private readonly HashSet<long> _fromConfiguration = [];

    public ChatRegistry(string localConfigPath, AppSettings settings, ILogger<ChatRegistry> log)
    {
        _path = localConfigPath;
        _settings = settings;
        _log = log;
        Load();
    }

    /// <summary>The settings file the registry reads and writes.</summary>
    public string Path => _path;

    public IReadOnlyList<ChatRecord> Approved
    {
        get { lock (_gate) return _approved.Values.OrderBy(c => c.ChatId).ToList(); }
    }

    public IReadOnlyList<ChatRecord> Denied
    {
        get { lock (_gate) return _denied.Values.OrderBy(c => c.ChatId).ToList(); }
    }

    public bool IsApproved(long chatId)
    {
        lock (_gate) return _approved.ContainsKey(chatId);
    }

    public bool IsDenied(long chatId)
    {
        lock (_gate) return _denied.ContainsKey(chatId);
    }

    /// <summary>When this chat was declined, or null when it never was.</summary>
    public DateTime? DeniedAt(long chatId)
    {
        lock (_gate) return _denied.TryGetValue(chatId, out var record) ? record.SinceUtc : null;
    }

    public void Approve(ChatRecord record)
    {
        lock (_gate)
        {
            _denied.Remove(record.ChatId);
            _approved[record.ChatId] = record with { SinceUtc = DateTime.UtcNow };
            Save();
        }

        _log.LogInformation("Chat {ChatId} ({Title}) approved.", record.ChatId, record.DisplayName);
    }

    public void Deny(ChatRecord record)
    {
        lock (_gate)
        {
            _approved.Remove(record.ChatId);
            _denied[record.ChatId] = record with { SinceUtc = DateTime.UtcNow };
            Save();
        }

        _log.LogInformation("Chat {ChatId} ({Title}) declined.", record.ChatId, record.DisplayName);
    }

    /// <summary>True when the id is also set outside the file (environment or appsettings.json).</summary>
    public bool IsConfigured(long chatId)
    {
        lock (_gate) return _fromConfiguration.Contains(chatId);
    }

    /// <summary>
    /// Refreshes the display name of a chat that is already known. Names are not kept in the
    /// settings file, so they are learned again from the next incoming message.
    /// </summary>
    public void Note(ChatRecord record)
    {
        if (record.ChatId == 0)
            return;

        static string Prefer(string incoming, string known)
            => string.IsNullOrWhiteSpace(incoming) ? known : incoming;

        lock (_gate)
        {
            if (_approved.TryGetValue(record.ChatId, out var approved))
                _approved[record.ChatId] = approved with
                {
                    Type = Prefer(record.Type, approved.Type),
                    Title = Prefer(record.Title, approved.Title),
                    Username = Prefer(record.Username, approved.Username)
                };
            else if (_denied.TryGetValue(record.ChatId, out var denied))
                _denied[record.ChatId] = denied with
                {
                    Type = Prefer(record.Type, denied.Type),
                    Title = Prefer(record.Title, denied.Title),
                    Username = Prefer(record.Username, denied.Username)
                };
        }
    }

    /// <summary>Removes a chat from both lists – the next contact starts over.</summary>
    public bool Forget(long chatId)
    {
        bool removed;
        lock (_gate)
        {
            removed = _approved.Remove(chatId) | _denied.Remove(chatId);
            if (!removed)
                return false;

            // An id that comes from the environment is not ours to remove: it is back on the next start.
            if (_fromConfiguration.Contains(chatId))
                Add(chatId, _settings.Telegram.AllowedChatIds.Contains(chatId));

            Save();
        }

        return removed;
    }

    // ------------------------------------------------------------------ persistence

    private void Load()
    {
        var allowed = new List<long>();
        var denied = new List<long>();

        // 1) ids supplied through environment variables or the versioned appsettings.json
        allowed.AddRange(_settings.Telegram.AllowedChatIds);
        denied.AddRange(_settings.Telegram.DeniedChatIds);
        foreach (var chatId in allowed)
            _fromConfiguration.Add(chatId);
        foreach (var chatId in denied)
            _fromConfiguration.Add(chatId);

        // 2) the ids in the local settings file – written by the setup assistant and the approval flow
        foreach (var (chatId, approved) in ReadFileIds())
            (approved ? allowed : denied).Add(chatId);

        // A declined chat stays blocked, even when the same id also appears in the allowlist.
        foreach (var chatId in allowed.Except(denied))
            Add(chatId, approved: true);
        foreach (var chatId in denied)
            Add(chatId, approved: false);

        _log.LogInformation(
            "Chat allowlist ({Path}): {Approved} released, {Denied} declined.",
            _path, _approved.Count, _denied.Count);
    }

    /// <summary>Denied wins over approved, so the arrays are read in that order.</summary>
    private void Add(long chatId, bool approved)
    {
        if (chatId == 0)
            return;

        var record = new ChatRecord(chatId, string.Empty, string.Empty, string.Empty, DateTime.UtcNow);
        if (approved)
        {
            _denied.Remove(chatId);
            _approved[chatId] = record;
        }
        else
        {
            _approved.Remove(chatId);
            _denied[chatId] = record;
        }
    }

    private IEnumerable<(long ChatId, bool Approved)> ReadFileIds()
    {
        if (!File.Exists(_path))
            yield break;

        JsonArray? allowed = null, denied = null;
        try
        {
            var telegram = ConfigWriter.Load(_path)["Telegram"]?.AsObject();
            allowed = telegram?["AllowedChatIds"] as JsonArray;
            denied = telegram?["DeniedChatIds"] as JsonArray;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.LogError(ex, "{Path} could not be read – starting with an empty allowlist.", _path);
            yield break;
        }

        foreach (var (array, approved) in new[] { (allowed, true), (denied, false) })
        {
            if (array is null)
                continue;

            foreach (var node in array)
            {
                // ToJsonString keeps this exception-free: a number becomes "123", anything else fails to parse.
                if (node is not null && long.TryParse(node.ToJsonString(), out var chatId))
                    yield return (chatId, approved);
            }
        }
    }

    /// <summary>Caller must hold <see cref="_gate"/>. Only the two id arrays are touched, every other key in the file survives.</summary>
    private void Save()
    {
        var fileName = System.IO.Path.GetFileName(_path);
        if (fileName.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase))
        {
            _log.LogError("Refusing to write chat ids into {Path}: that file is under version control.", _path);
            return;
        }

        try
        {
            var root = ConfigWriter.Load(_path);
            var telegram = ConfigWriter.Section(root, "Telegram");
            telegram["AllowedChatIds"] = Ids(_approved.Keys);
            telegram["DeniedChatIds"] = Ids(_denied.Keys);
            ConfigWriter.Save(_path, root);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "Chat allowlist could not be written to {Path}.", _path);
        }
    }

    private static JsonArray Ids(IEnumerable<long> chatIds)
    {
        var array = new JsonArray();
        foreach (var chatId in chatIds.OrderBy(id => id))
            array.Add(JsonValue.Create(chatId));

        return array;
    }
}
