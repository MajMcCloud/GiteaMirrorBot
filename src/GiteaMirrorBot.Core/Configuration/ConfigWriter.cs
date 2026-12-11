using System.Text.Json;
using System.Text.Json.Nodes;

namespace GiteaMirrorBot.Core.Configuration;

/// <summary>Everything the setup assistant collected.</summary>
public sealed record SetupConfig
{
    public required string InstanceName { get; init; }
    public required string TelegramApiKey { get; init; }
    public required long GroupId { get; init; }
    public required int TopicId { get; init; }
    public required IReadOnlyList<long> AdminChatIds { get; init; }
    public required bool ApprovalEnabled { get; init; }

    /// <summary>Every chat that may use the bot (target chat, admin chats and the released ones).</summary>
    public required IReadOnlyList<long> AllowedChatIds { get; init; }
    public required string GiteaBaseUrl { get; init; }
    public required string GiteaApiKey { get; init; }
    public required string HttpUrls { get; init; }
}

/// <summary>
/// SA-08 – writes the wizard result into <c>appsettings.local.json</c>. Existing keys survive,
/// and <c>appsettings.json</c> (the file that is under version control) is never touched.
/// </summary>
public static class ConfigWriter
{
    public const string LocalFileName = "appsettings.local.json";

    private static readonly JsonSerializerOptions Pretty = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static void Write(string path, SetupConfig config)
    {
        if (Path.GetFileName(path).Equals("appsettings.json", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The versioned appsettings.json must never be written by the wizard.", nameof(path));

        var root = Load(path);
        Merge(root, config);
        Save(path, root);
    }

    /// <summary>Writes a JSON document atomically (temp file + move), creating missing directories.</summary>
    public static void Save(string path, JsonObject root)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temp = path + ".tmp";
        File.WriteAllText(temp, root.ToJsonString(Pretty));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>Applies the wizard values onto an existing JSON document (keys stay in place).</summary>
    public static JsonObject Merge(JsonObject root, SetupConfig config)
    {
        Section(root, "Instance")["Name"] = config.InstanceName;

        var telegram = Section(root, "Telegram");
        telegram["ApiKey"] = config.TelegramApiKey;
        telegram["GroupId"] = config.GroupId;
        telegram["TopicId"] = config.TopicId;

        var adminChats = new JsonArray();
        foreach (var chatId in config.AdminChatIds)
            adminChats.Add(JsonValue.Create(chatId));
        telegram["AdminChatIds"] = adminChats;

        var allowedChats = new JsonArray();
        foreach (var chatId in config.AllowedChatIds)
            allowedChats.Add(JsonValue.Create(chatId));
        telegram["AllowedChatIds"] = allowedChats;

        telegram["ApprovalEnabled"] = config.ApprovalEnabled;

        var gitea = Section(root, "Gitea");
        gitea["BaseUrl"] = config.GiteaBaseUrl;
        gitea["ApiKey"] = config.GiteaApiKey;
        gitea.Remove("Token");   // the legacy key name must not shadow the new one

        var http = Section(root, "Http");
        http["Urls"] = config.HttpUrls;

        return root;
    }

    public static JsonObject Load(string path)
    {
        if (!File.Exists(path))
            return [];

        try
        {
            return JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            // A broken local file must not stop the assistant – it is rewritten completely.
            return [];
        }
    }

    /// <summary>Returns an existing section or creates it, leaving the other keys alone.</summary>
    public static JsonObject Section(JsonObject root, string name)
    {
        if (root[name] is JsonObject existing)
            return existing;

        var created = new JsonObject();
        root[name] = created;
        return created;
    }
}
