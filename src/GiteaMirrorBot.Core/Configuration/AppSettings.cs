namespace GiteaMirrorBot.Core.Configuration;

/// <summary>The collected, validated runtime configuration (appsettings.json + environment variables).</summary>
public sealed class AppSettings
{
    public InstanceSettings Instance { get; init; } = new();
    public TelegramSettings Telegram { get; init; } = new();
    public GiteaSettings Gitea { get; init; } = new();
    public HttpSettings Http { get; init; } = new();
    public StorageSettings Storage { get; init; } = new();

    /// <summary>The path Gitea can post its notifications to (used for the console banner).</summary>
    public const string WebhookPath = "/api/gitea/webhook";

    /// <summary>
    /// Absolute path of <see cref="StorageSettings.LocalConfigFile"/>. Relative values are resolved
    /// against the content root, which is also where the configuration system looks for it.
    /// </summary>
    public string ResolveLocalConfigFile(string contentRoot)
    {
        var file = string.IsNullOrWhiteSpace(Storage.LocalConfigFile)
            ? StorageSettings.DefaultLocalConfigFile
            : Storage.LocalConfigFile;

        return Path.GetFullPath(Path.IsPathRooted(file) ? file : Path.Combine(contentRoot, file));
    }

    /// <summary>Reports all missing required values without throwing an exception.</summary>
    public bool TryValidate(out string failure)
    {
        var missing = new List<string>();

        if (!TelegramSettings.IsSet(Telegram.ApiKey))
            missing.Add("Telegram:ApiKey (the bot token from @BotFather; environment variable: API_KEY)");

        if (Telegram.GroupId == 0)
            missing.Add("Telegram:GroupId (chat id of the target group, e.g. -1001234567890; environment variable: Telegram__GroupId)");

        if (string.IsNullOrWhiteSpace(Gitea.BaseUrl))
            missing.Add("Gitea:BaseUrl (URL of Gitea Mirror, e.g. https://gitea-mirror.example.com; environment variable: GITEA_BASE_URL)");

        if (!GiteaSettings.IsSet(Gitea.ApiKey))
            missing.Add("Gitea:ApiKey (API key created in Gitea Mirror, header \"x-api-key\"; environment variable: GITEA_API_KEY)");

        if (string.IsNullOrWhiteSpace(Http.Urls))
            missing.Add("Http:Urls (e.g. http://0.0.0.0:5080; environment variable: Http__Urls)");

        // Approval without an admin chat can never be answered -> treat it as incomplete.
        if (Telegram.ApprovalEnabled && Telegram.AdminChatIds.Count == 0)
            missing.Add("Telegram:AdminChatIds (private chats allowed to approve new chats; environment variable: Telegram__AdminChatIds)");

        failure = missing.Count == 0
            ? string.Empty
            : "Incomplete configuration. Missing:" +
              Environment.NewLine + "  - " + string.Join(Environment.NewLine + "  - ", missing) +
              Environment.NewLine + "Template: appsettings.example.json";

        return missing.Count == 0;
    }
}

public sealed class InstanceSettings
{
    /// <summary>Label used when the operator did not pick one.</summary>
    public const string DefaultName = "GiteaMirrorBot";

    /// <summary>
    /// Free label for this instance, e.g. "Floh's repo-archive". It appears in the welcome,
    /// status and approval messages so several mirror instances can be told apart.
    /// </summary>
    public string Name { get; init; } = DefaultName;
}

public sealed class TelegramSettings
{
    /// <summary>The token placeholder of appsettings.example.json – a copied template is not configured.</summary>
    public const string ExampleApiKey = "123456:AAA...";

    /// <summary>True when <paramref name="apiKey"/> holds a real value and not the template placeholder.</summary>
    public static bool IsSet(string? apiKey)
        => !string.IsNullOrWhiteSpace(apiKey) && apiKey.Trim() != ExampleApiKey;

    /// <summary>Bot token. Must not live in the source.</summary>
    public string ApiKey { get; init; } = string.Empty;

    /// <summary>
    /// Chat id of the group (negative). Target for notifications without an active session.
    /// Additional chats become active through the approval list or as admin chat
    /// (see Chats/ChatAccessPolicy.cs).
    /// </summary>
    public long GroupId { get; init; }

    /// <summary>
    /// Forum topic (message_thread_id) that Gitea notifications are pushed into.
    /// 0 = General topic.
    /// </summary>
    public int TopicId { get; init; }

    /// <summary>
    /// Private chats whose users may approve or decline new chats. They may always talk to
    /// the bot and receive the approval questions (see Chats/ChatAccessPolicy.cs).
    /// </summary>
    public IReadOnlyList<long> AdminChatIds { get; init; } = Array.Empty<long>();

    /// <summary>
    /// Ask the admin chats whenever an unknown chat contacts the bot. When false the bot stays
    /// completely silent towards unknown chats (stealth mode) – the behaviour before SA-04.
    /// </summary>
    public bool ApprovalEnabled { get; init; }

    /// <summary>
    /// Chats that may use the bot without an approval question. The setup assistant writes every
    /// chat it discovered into the local settings file; a runtime approval is added there too.
    /// </summary>
    public IReadOnlyList<long> AllowedChatIds { get; init; } = Array.Empty<long>();

    /// <summary>
    /// Chats an admin declined. They stay blocked until /forget removes them from the list.
    /// </summary>
    public IReadOnlyList<long> DeniedChatIds { get; init; } = Array.Empty<long>();
}

public sealed class GiteaSettings
{
    /// <summary>The placeholders of appsettings.example.json – a copied template is not configured.</summary>
    public const string ExampleBaseUrl = "https://gitea.example.com";
    public const string ExampleApiKey = "0123456789abcdef";

    /// <summary>True when <paramref name="apiKey"/> holds a real value and not the template placeholder.</summary>
    public static bool IsSet(string? apiKey)
        => !string.IsNullOrWhiteSpace(apiKey) && apiKey.Trim() != ExampleApiKey;

    public string BaseUrl { get; init; } = string.Empty;

    /// <summary>
    /// API key of the Gitea instance. Sent as the <c>x-api-key</c> header.
    /// Must not live in the source (appsettings.local.json or the GITEA_API_KEY environment variable).
    /// </summary>
    public string ApiKey { get; init; } = string.Empty;
}

public sealed class HttpSettings
{
    /// <summary>Kestrel bind addresses, e.g. "http://0.0.0.0:5080".</summary>
    public string Urls { get; init; } = "http://0.0.0.0:5080";
}

public sealed class StorageSettings
{
    /// <summary>
    /// Settings file the assistant writes and that also holds the chat allow/deny lists. It is
    /// git-ignored; a container points it into a writable volume (see the Dockerfile).
    /// </summary>
    public const string DefaultLocalConfigFile = "appsettings.local.json";

    /// <summary>Local settings file. Relative paths resolve against the content root.</summary>
    public string LocalConfigFile { get; init; } = DefaultLocalConfigFile;
}
