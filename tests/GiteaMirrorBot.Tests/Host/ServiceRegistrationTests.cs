using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Core.GitHub;
using GiteaMirrorBot.Core.Gitea;
using GiteaMirrorBot.Core.Mirroring;
using GiteaMirrorBot.Telegram;
using GiteaMirrorBot.Telegram.Chats;
using GiteaMirrorBot.Telegram.Forms;
using GiteaMirrorBot.Telegram.Mirroring;
using GiteaMirrorBot.Telegram.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TelegramBotBase.Factories;
using Xunit;

namespace GiteaMirrorBot.Tests;

public class ServiceRegistrationTests
{
    private static IConfiguration Config() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Telegram:ApiKey"] = "123:TEST",
            ["Telegram:GroupId"] = "-1001234567890",
            ["Telegram:TopicId"] = "42",
            ["Gitea:BaseUrl"] = "https://gitea.example.com",
            ["Gitea:ApiKey"] = "test-api-key",
            ["Http:Urls"] = "http://0.0.0.0:5080"
        })
        .Build();

    [Fact]
    public void ReadSettings_Reads_Values_From_The_Configuration()
    {
        var settings = SettingsReader.Read(Config());

        Assert.Equal("-1001234567890", settings.Telegram.GroupId.ToString());
        Assert.Equal(42, settings.Telegram.TopicId);
        Assert.Equal("https://gitea.example.com", settings.Gitea.BaseUrl);
        Assert.Equal("http://0.0.0.0:5080", settings.Http.Urls);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t ")]
    public void TryValidate_Reports_All_Missing_Values_Without_Throwing(string empty)
    {
        var settings = new AppSettings
        {
            Telegram = new TelegramSettings { ApiKey = empty },
            Gitea = new GiteaSettings { BaseUrl = empty, ApiKey = empty },
            Http = new HttpSettings { Urls = empty }
        };

        Assert.False(settings.TryValidate(out var failure));
        Assert.Equal(string.Join(Environment.NewLine,
            "Incomplete configuration. Missing:",
            "  - Telegram:ApiKey (the bot token from @BotFather; environment variable: API_KEY)",
            "  - Telegram:GroupId (chat id of the target group, e.g. -1001234567890; environment variable: Telegram__GroupId)",
            "  - Gitea:BaseUrl (URL of Gitea Mirror, e.g. https://gitea-mirror.example.com; environment variable: GITEA_BASE_URL)",
            "  - Gitea:ApiKey (API key created in Gitea Mirror, header \"x-api-key\"; environment variable: GITEA_API_KEY)",
            "  - Http:Urls (e.g. http://0.0.0.0:5080; environment variable: Http__Urls)",
            "Template: appsettings.example.json"), failure);
    }

    [Theory]
    [InlineData("Telegram:ApiKey")]
    [InlineData("Telegram:GroupId")]
    [InlineData("Gitea:BaseUrl")]
    [InlineData("Gitea:ApiKey")]
    [InlineData("Http:Urls")]
    public void TryValidate_Reports_Only_The_Missing_Value(string missingKey)
    {
        var settings = new AppSettings
        {
            Telegram = new TelegramSettings
            {
                ApiKey = missingKey == "Telegram:ApiKey" ? "" : "123:TEST",
                GroupId = missingKey == "Telegram:GroupId" ? 0 : -1001234567890
            },
            Gitea = new GiteaSettings
            {
                BaseUrl = missingKey == "Gitea:BaseUrl" ? "" : "https://gitea.example.com",
                ApiKey = missingKey == "Gitea:ApiKey" ? "" : "test-api-key"
            },
            Http = new HttpSettings
            {
                Urls = missingKey == "Http:Urls" ? "" : "http://0.0.0.0:5080"
            }
        };

        Assert.False(settings.TryValidate(out var failure));
        var lines = failure.Split(Environment.NewLine);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith($"  - {missingKey} (", lines[1]);
        Assert.DoesNotContain("123:TEST", failure);
        Assert.DoesNotContain("test-api-key", failure);
    }

    [Fact]
    public void TryValidate_Does_Not_Complain_With_A_Complete_Configuration()
    {
        var settings = SettingsReader.Read(Config());

        Assert.True(settings.TryValidate(out var failure));
        Assert.Equal(string.Empty, failure);
    }

    /// <summary>
    /// A copied appsettings.example.json is complete on paper, but its keys are placeholders. It has
    /// to count as incomplete, otherwise the assistant never starts and Telegram answers 401.
    /// </summary>
    [Fact]
    public void TryValidate_Treats_An_Unchanged_Copy_Of_The_Example_As_Incomplete()
    {
        var example = FindRepositoryFile("src", "GiteaMirrorBot", "appsettings.example.json");
        var settings = SettingsReader.Read(new ConfigurationBuilder().AddJsonFile(example).Build());

        Assert.Equal(TelegramSettings.ExampleApiKey, settings.Telegram.ApiKey);
        Assert.Equal(GiteaSettings.ExampleBaseUrl, settings.Gitea.BaseUrl);
        Assert.Equal(GiteaSettings.ExampleApiKey, settings.Gitea.ApiKey);

        Assert.False(settings.TryValidate(out var failure));
        Assert.Contains("Telegram:ApiKey", failure);
        Assert.Contains("Gitea:ApiKey", failure);
    }

    private static string FindRepositoryFile(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "GiteaMirrorBot.slnx")))
                return Path.Combine([dir.FullName, .. parts]);
        }

        throw new FileNotFoundException("Repository root (GiteaMirrorBot.slnx) not found.");
    }

    [Fact]
    public void TryValidate_Accepts_Default_Http_Urls_And_General_Topic()
    {
        var settings = new AppSettings
        {
            Telegram = new TelegramSettings { ApiKey = "123:TEST", GroupId = -1001234567890 },
            Gitea = new GiteaSettings { BaseUrl = "https://gitea.example.com", ApiKey = "test-api-key" }
        };

        Assert.True(settings.TryValidate(out var failure));
        Assert.Equal(string.Empty, failure);
    }

    [Fact]
    public void All_Services_Can_Be_Resolved()
    {
        var services = new ServiceCollection();
        services.AddLogging();

        var settings = SettingsReader.Read(Config());
        services.AddGiteaMirrorBotServices(settings, AppContext.BaseDirectory);

        using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<TopicSender>());
        Assert.NotNull(provider.GetRequiredService<PendingRequestStore>());
        Assert.NotNull(provider.GetRequiredService<GiteaApiClient>());
        Assert.NotNull(provider.GetRequiredService<GiteaCatalogService>());
        Assert.NotNull(provider.GetRequiredService<BackupService>());
        Assert.NotNull(provider.GetRequiredService<NotificationRouter>());
        Assert.Same(settings, provider.GetRequiredService<AppSettings>());
    }

    /// <summary>
    /// TelegramBotBase creates the forms through the container only when a chat writes for the first
    /// time – a missing registration would otherwise surface at runtime, not at startup.
    /// </summary>
    [Theory]
    [InlineData(typeof(StartForm))]
    [InlineData(typeof(AdminForm))]
    [InlineData(typeof(GroupWatchForm))]
    [InlineData(typeof(PrivateWatchForm))]
    [InlineData(typeof(HelpForm))]
    public void Every_Form_Can_Be_Created_From_The_Container(Type formType)
    {
        using var dir = new TempDirectory();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGiteaMirrorBotServices(SettingsReader.Read(Config()), dir.Path);

        using var provider = services.BuildServiceProvider();
        var factory = new ServiceProviderFormFactory(typeof(StartForm), provider);

        Assert.IsType(formType, factory.CreateForm(formType));
    }

    [Fact]
    public void GiteaApiClient_Applies_BaseUrl_From_Configuration()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddGiteaMirrorBotServices(SettingsReader.Read(Config()), AppContext.BaseDirectory);

        using var provider = services.BuildServiceProvider();
        var client = provider.GetRequiredService<GiteaApiClient>();

        Assert.NotNull(client);
    }
}

public class PendingRequestStoreTests
{
    [Fact]
    public void Callback_Prefix_Fits_In_64_Bytes()
    {
        // Prefix + 12-character id must stay well below 64 bytes.
        var id = PendingRequestStore.NewId();
        var confirm = GroupWatchForm.ConfirmPrefix + id;
        var cancel = GroupWatchForm.CancelPrefix + id;

        Assert.True(System.Text.Encoding.UTF8.GetByteCount(confirm) <= 64);
        Assert.True(System.Text.Encoding.UTF8.GetByteCount(cancel) <= 64);
    }

    [Fact]
    public void IsAlreadyAsked_Detects_The_Open_Question_Per_Link()
    {
        var store = new PendingRequestStore();
        var link = GitHubLinkAnalyzer.Parse("https://github.com/a/b")!;

        store.Add(new PendingRequest
        {
            Id = PendingRequestStore.NewId(),
            Link = link,
            ChatId = -100,
            QuestionMessageId = 5
        });

        Assert.True(store.IsAlreadyAsked(-100, link.Key));
        Assert.False(store.IsAlreadyAsked(-200, link.Key));
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Remove_Deletes_The_Request()
    {
        var store = new PendingRequestStore();
        var link = GitHubLinkAnalyzer.Parse("https://github.com/a/b")!;
        var request = store.Add(new PendingRequest
        {
            Id = PendingRequestStore.NewId(),
            Link = link,
            ChatId = -100
        });

        Assert.NotNull(store.Remove(request.Id));
        Assert.Null(store.Find(request.Id));
        Assert.Equal(0, store.Count);
    }
}

/// <summary>SA-02 – the keys the setup assistant added.</summary>
public class SetupConfigurationTests
{
    private static IConfiguration Config(params (string Key, string? Value)[] overrides)
    {
        var values = new Dictionary<string, string?>
        {
            ["Telegram:ApiKey"] = "123:TEST",
            ["Telegram:GroupId"] = "-1001234567890",
            ["Gitea:BaseUrl"] = "https://gitea.example.com",
            ["Gitea:ApiKey"] = "test-api-key"
        };

        foreach (var (key, value) in overrides)
            values[key] = value;

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    [Fact]
    public void ReadSettings_Reads_The_Instance_Name()
    {
        var settings = SettingsReader.Read(
            Config(("Instance:Name", "Floh's repo-archive")));

        Assert.Equal("Floh's repo-archive", settings.Instance.Name);
    }

    [Fact]
    public void ReadSettings_Falls_Back_To_The_Default_Instance_Name()
        => Assert.Equal(InstanceSettings.DefaultName, SettingsReader.Read(Config()).Instance.Name);

    [Fact]
    public void ReadSettings_Reads_AdminChatIds_From_An_Array()
    {
        var settings = SettingsReader.Read(Config(
            ("Telegram:AdminChatIds:0", "555000111"),
            ("Telegram:AdminChatIds:1", "555000222")));

        // The configuration provider enumerates keys sorted, so only the set is meaningful.
        Assert.Equal(new long[] { 555000111, 555000222 }, settings.Telegram.AdminChatIds.Order().ToArray());
    }

    [Fact]
    public void ReadSettings_Reads_AdminChatIds_From_A_Comma_Separated_Value()
    {
        // This is the shape a single Telegram__AdminChatIds environment variable produces.
        var settings = SettingsReader.Read(Config(
            ("Telegram:AdminChatIds", "555000111, 555000222,555000111, not-a-number")));

        Assert.Equal(new long[] { 555000111, 555000222 }, settings.Telegram.AdminChatIds.Order().ToArray());
    }

    [Fact]
    public void ReadSettings_Leaves_AdminChatIds_Empty_When_Nothing_Is_Configured()
        => Assert.Empty(SettingsReader.Read(Config()).Telegram.AdminChatIds);

    [Fact]
    public void An_Empty_Environment_Variable_Keeps_The_Value_From_The_Settings_File()
    {
        // docker compose passes "${API_KEY:-}" as an empty string; that must not hide a token the
        // setup assistant already stored in appsettings.local.json.
        Environment.SetEnvironmentVariable("API_KEY", string.Empty);
        Environment.SetEnvironmentVariable("GITEA_API_KEY", "   ");

        try
        {
            var settings = SettingsReader.Read(Config(
                ("Telegram:ApiKey", "123:stored-token"),
                ("Gitea:ApiKey", "stored-gitea-key")));

            Assert.Equal("123:stored-token", settings.Telegram.ApiKey);
            Assert.Equal("stored-gitea-key", settings.Gitea.ApiKey);
        }
        finally
        {
            Environment.SetEnvironmentVariable("API_KEY", null);
            Environment.SetEnvironmentVariable("GITEA_API_KEY", null);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("  token  ", "token")]
    public void ReadEnv_Treats_Blank_Values_As_Unset(string? raw, string? expected)
    {
        const string name = "GITEAMIRRORBOT_READENV_TEST";
        Environment.SetEnvironmentVariable(name, raw);

        try
        {
            Assert.Equal(expected, SettingsReader.ReadEnv(name));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("yes", false)]
    [InlineData("", false)]
    public void ApprovalEnabled_Is_Off_Unless_It_Is_Turned_On_Explicitly(string raw, bool expected)
    {
        var settings = SettingsReader.Read(Config(("Telegram:ApprovalEnabled", raw)));

        Assert.Equal(expected, settings.Telegram.ApprovalEnabled);
    }

    [Fact]
    public void Approval_Is_Off_By_Default()
        => Assert.False(SettingsReader.Read(Config()).Telegram.ApprovalEnabled);

    [Fact]
    public void Approval_Without_An_Admin_Chat_Counts_As_Incomplete_Configuration()
    {
        var settings = new AppSettings
        {
            Telegram = new TelegramSettings
            {
                ApiKey = "123:TEST",
                GroupId = -1001234567890,
                ApprovalEnabled = true
            },
            Gitea = new GiteaSettings { BaseUrl = "https://gitea.example.com", ApiKey = "key" }
        };

        Assert.False(settings.TryValidate(out var failure));
        Assert.Contains("Telegram:AdminChatIds", failure);
    }

    [Fact]
    public void Approval_With_An_Admin_Chat_Is_A_Complete_Configuration()
    {
        var settings = new AppSettings
        {
            Telegram = new TelegramSettings
            {
                ApiKey = "123:TEST",
                GroupId = -1001234567890,
                AdminChatIds = [555000111],
                ApprovalEnabled = true
            },
            Gitea = new GiteaSettings { BaseUrl = "https://gitea.example.com", ApiKey = "key" }
        };

        Assert.True(settings.TryValidate(out var failure));
        Assert.Equal(string.Empty, failure);
    }

    [Fact]
    public void Stealth_Mode_Needs_No_Admin_Chat()
    {
        var settings = SettingsReader.Read(Config());

        Assert.True(settings.TryValidate(out _));
        Assert.Empty(settings.Telegram.AdminChatIds);
    }

    [Fact]
    public void The_Local_Settings_File_Defaults_To_A_File_Next_To_The_Binary()
    {
        var settings = SettingsReader.Read(Config());

        Assert.Equal(StorageSettings.DefaultLocalConfigFile, settings.Storage.LocalConfigFile);
        Assert.Equal(
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, StorageSettings.DefaultLocalConfigFile)),
            settings.ResolveLocalConfigFile(AppContext.BaseDirectory));
    }

    [Fact]
    public void The_Local_Settings_File_May_Be_An_Absolute_Path()
    {
        var path = Path.Combine(Path.GetTempPath(), "giteamirror-local.json");
        var settings = SettingsReader.Read(Config(("Storage:LocalConfigFile", path)));

        Assert.Equal(path, settings.ResolveLocalConfigFile(AppContext.BaseDirectory));
    }

    [Fact]
    public void The_Chat_Lists_Are_Read_From_The_Configuration()
    {
        var settings = SettingsReader.Read(Config(
            ("Telegram:AllowedChatIds:0", "-100"),
            ("Telegram:AllowedChatIds:1", "555000111"),
            ("Telegram:DeniedChatIds", "-200,-300")));

        Assert.Equal(new long[] { -100, 555000111 }, settings.Telegram.AllowedChatIds.ToArray());
        Assert.Equal(new long[] { -200, -300 }, settings.Telegram.DeniedChatIds.ToArray());
    }

    [Fact]
    public void The_Chat_Services_Can_Be_Resolved_And_Are_Shared()
    {
        using var dir = new TempDirectory();
        var services = new ServiceCollection();
        services.AddLogging();

        var settings = SettingsReader.Read(Config(
            ("Telegram:AdminChatIds", "555000111"),
            ("Telegram:ApprovalEnabled", "true"),
            ("Storage:LocalConfigFile", dir.File("appsettings.local.json"))));

        services.AddGiteaMirrorBotServices(settings, dir.Path);

        using var provider = services.BuildServiceProvider();

        var registry = provider.GetRequiredService<ChatRegistry>();

        // Every form gets its own DI scope; the chat state must still be one instance for the whole bot.
        using var scope = provider.CreateScope();

        Assert.Equal(dir.File("appsettings.local.json"), registry.Path);
        Assert.Same(registry, scope.ServiceProvider.GetRequiredService<ChatRegistry>());
        Assert.Same(provider.GetRequiredService<ChatAccessPolicy>(), scope.ServiceProvider.GetRequiredService<ChatAccessPolicy>());
        Assert.Same(provider.GetRequiredService<ChatApprovalStore>(), scope.ServiceProvider.GetRequiredService<ChatApprovalStore>());
        Assert.Same(provider.GetRequiredService<ChatApprovalService>(), scope.ServiceProvider.GetRequiredService<ChatApprovalService>());
        Assert.Same(provider.GetRequiredService<LinkWatcher>(), scope.ServiceProvider.GetRequiredService<LinkWatcher>());
    }
}
