using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Telegram;
using Microsoft.Extensions.Logging.Abstractions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Xunit;

namespace GiteaMirrorBot.Tests;

internal static class TestRegistries
{
    public static ChatRegistry Create(string directory, AppSettings? settings = null)
        => new(System.IO.Path.Combine(directory, "appsettings.local.json"),
               settings ?? new AppSettings(),
               NullLogger<ChatRegistry>.Instance);
}

public class ChatAccessPolicyTests
{
    private const long Group = -1001234567890;
    private const long Admin = 555000111;
    private const long Other = -999888777;

    private static ChatAccessPolicy CreatePolicy(
        ChatRegistry registry,
        long groupId = Group,
        bool withAdmin = true)
        => new(new AppSettings
        {
            Telegram = new TelegramSettings
            {
                ApiKey = "123:TEST",
                GroupId = groupId,
                AdminChatIds = withAdmin ? [Admin] : Array.Empty<long>(),
                ApprovalEnabled = true
            }
        }, registry);

    [Fact]
    public void The_Configured_Group_Is_Allowed()
    {
        using var dir = new TempDirectory();
        var policy = CreatePolicy(TestRegistries.Create(dir.Path));

        Assert.Equal(ChatAccessPolicy.Access.AllowedGroup, policy.Decide(Group));
        Assert.True(policy.IsAllowed(Group));
    }

    [Fact]
    public void An_Admin_Chat_Is_Allowed_And_Recognised_As_Admin()
    {
        using var dir = new TempDirectory();
        var policy = CreatePolicy(TestRegistries.Create(dir.Path));

        Assert.Equal(ChatAccessPolicy.Access.AdminChat, policy.Decide(Admin));
        Assert.True(policy.IsAdmin(Admin));
        Assert.True(policy.IsAllowed(Admin));
    }

    [Fact]
    public void An_Approved_Chat_Is_Allowed_Even_Without_Being_The_Configured_Group()
    {
        using var dir = new TempDirectory();
        var registry = TestRegistries.Create(dir.Path);
        registry.Approve(new ChatRecord(Other, "group", "Repo team", string.Empty, DateTime.UtcNow));

        var policy = CreatePolicy(registry);

        Assert.Equal(ChatAccessPolicy.Access.ApprovedChat, policy.Decide(Other));
        Assert.True(policy.IsAllowed(Other));
    }

    [Fact]
    public void An_Unknown_Chat_Is_Reported_As_Unknown_Not_Allowed()
    {
        using var dir = new TempDirectory();
        var policy = CreatePolicy(TestRegistries.Create(dir.Path));

        Assert.Equal(ChatAccessPolicy.Access.UnknownChat, policy.Decide(-111222333));
        Assert.False(policy.IsAllowed(-111222333));
    }

    [Fact]
    public void A_Declined_Chat_Stays_Blocked()
    {
        using var dir = new TempDirectory();
        var registry = TestRegistries.Create(dir.Path);
        registry.Deny(new ChatRecord(Other, "group", "Repo team", string.Empty, DateTime.UtcNow));

        var policy = CreatePolicy(registry);

        Assert.Equal(ChatAccessPolicy.Access.DeniedChat, policy.Decide(Other));
        Assert.False(policy.IsAllowed(Other));
    }

    [Fact]
    public void Without_Any_Configuration_Every_Chat_Is_NotConfigured()
    {
        using var dir = new TempDirectory();
        var policy = CreatePolicy(TestRegistries.Create(dir.Path), groupId: 0, withAdmin: false);

        Assert.Equal(ChatAccessPolicy.Access.NotConfigured, policy.Decide(Other));
        Assert.False(policy.IsAllowed(Other));
    }

    [Fact]
    public void A_Missing_Chat_Id_Is_Unknown()
    {
        using var dir = new TempDirectory();
        var policy = CreatePolicy(TestRegistries.Create(dir.Path));

        Assert.Equal(ChatAccessPolicy.Access.Unknown, policy.Decide(0));
        Assert.Equal(ChatAccessPolicy.Access.Unknown, policy.Decide(TelegramChat.ChatIdOf((Message?)null)));
        Assert.False(policy.IsAllowed(0));
    }

    [Fact]
    public void An_Admin_Chat_Wins_Over_The_Approval_List()
    {
        using var dir = new TempDirectory();
        var registry = TestRegistries.Create(dir.Path);
        registry.Approve(new ChatRecord(Admin, "private", "Flo", "flo", DateTime.UtcNow));

        Assert.Equal(ChatAccessPolicy.Access.AdminChat, CreatePolicy(registry).Decide(Admin));
    }

    [Fact]
    public void Decide_Reads_The_Chat_Id_Out_Of_The_Message()
    {
        using var dir = new TempDirectory();
        var policy = CreatePolicy(TestRegistries.Create(dir.Path));
        var message = new Message { Chat = new Chat { Id = Group, Type = ChatType.Supergroup } };

        Assert.Equal(ChatAccessPolicy.Access.AllowedGroup, policy.Decide(TelegramChat.ChatIdOf(message)));
    }

    [Fact]
    public void Describe_Is_Usable_In_Log_Entries()
        => Assert.Contains("admin", ChatAccessPolicy.Describe(ChatAccessPolicy.Access.AdminChat));
}

public class ChatRegistryTests
{
    private static ChatRecord Record(long chatId, string title = "Repo team")
        => new(chatId, "group", title, string.Empty, DateTime.UtcNow);

    [Fact]
    public void Approve_Moves_A_Declined_Chat_Into_The_Allowlist()
    {
        using var dir = new TempDirectory();
        var registry = TestRegistries.Create(dir.Path);

        registry.Deny(Record(-100));
        Assert.True(registry.IsDenied(-100));

        registry.Approve(Record(-100));

        Assert.True(registry.IsApproved(-100));
        Assert.False(registry.IsDenied(-100));
        Assert.Single(registry.Approved);
        Assert.Empty(registry.Denied);
    }

    [Fact]
    public void Deny_Removes_A_Previously_Approved_Chat()
    {
        using var dir = new TempDirectory();
        var registry = TestRegistries.Create(dir.Path);

        registry.Approve(Record(-100));
        registry.Deny(Record(-100));

        Assert.False(registry.IsApproved(-100));
        Assert.NotNull(registry.DeniedAt(-100));
    }

    [Fact]
    public void Forget_Takes_A_Chat_Out_Of_Both_Lists()
    {
        using var dir = new TempDirectory();
        var registry = TestRegistries.Create(dir.Path);

        registry.Approve(Record(-100));
        registry.Deny(Record(-200));

        Assert.True(registry.Forget(-100));
        Assert.False(registry.IsApproved(-100));
        Assert.False(registry.Forget(-300));
        Assert.True(registry.IsDenied(-200));
    }

    [Fact]
    public void Decisions_Survive_A_Restart()
    {
        using var dir = new TempDirectory();
        var path = dir.File("appsettings.local.json");

        var first = new ChatRegistry(path, new AppSettings(), NullLogger<ChatRegistry>.Instance);
        first.Approve(Record(-100, "Backups"));
        first.Deny(Record(-200, "Spam"));

        var second = new ChatRegistry(path, new AppSettings(), NullLogger<ChatRegistry>.Instance);

        Assert.True(second.IsApproved(-100));
        Assert.True(second.IsDenied(-200));

        // The settings file holds ids only; the name returns with the next message from that chat.
        Assert.Equal("-100", second.Approved.Single().DisplayName);
        second.Note(Record(-100, "Backups"));
        Assert.Equal("Backups", second.Approved.Single().DisplayName);
    }

    [Fact]
    public void Approving_Writes_The_Ids_Into_The_Settings_File_And_Keeps_Everything_Else()
    {
        using var dir = new TempDirectory();
        var path = dir.File("appsettings.local.json");
        File.WriteAllText(path,
            """{ "Telegram": { "ApiKey": "123:secret" }, "Gitea": { "BaseUrl": "http://localhost:3000" } }""");

        var registry = new ChatRegistry(path, new AppSettings(), NullLogger<ChatRegistry>.Instance);
        registry.Approve(Record(-100));
        registry.Deny(Record(-200));

        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)!);
        Assert.Equal("123:secret", (string?)root!["Telegram"]!["ApiKey"]);
        Assert.Equal("http://localhost:3000", (string?)root["Gitea"]!["BaseUrl"]);
        Assert.Equal([-100], root["Telegram"]!["AllowedChatIds"]!.AsArray().Select(n => (long)n!).ToArray());
        Assert.Equal([-200], root["Telegram"]!["DeniedChatIds"]!.AsArray().Select(n => (long)n!).ToArray());
    }

    [Fact]
    public void Forgetting_Removes_The_Id_From_The_Settings_File()
    {
        using var dir = new TempDirectory();
        var path = dir.File("appsettings.local.json");

        var registry = new ChatRegistry(path, new AppSettings(), NullLogger<ChatRegistry>.Instance);
        registry.Approve(Record(-100));
        Assert.True(registry.Forget(-100));

        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path)!);
        Assert.Empty(root!["Telegram"]!["AllowedChatIds"]!.AsArray());
    }

    [Fact]
    public void Ids_From_The_Environment_Are_Released_Without_Any_File()
    {
        using var dir = new TempDirectory();
        var settings = new AppSettings
        {
            Telegram = new TelegramSettings { AllowedChatIds = [-500], DeniedChatIds = [-600] }
        };

        var registry = TestRegistries.Create(dir.Path, settings);

        Assert.True(registry.IsApproved(-500));
        Assert.True(registry.IsDenied(-600));
        Assert.True(registry.IsConfigured(-500));
        Assert.False(File.Exists(dir.File("appsettings.local.json")));
    }

    [Fact]
    public void An_Environment_Id_Cannot_Be_Forgotten_For_Good()
    {
        using var dir = new TempDirectory();
        var settings = new AppSettings { Telegram = new TelegramSettings { AllowedChatIds = [-500] } };

        var registry = TestRegistries.Create(dir.Path, settings);

        Assert.True(registry.Forget(-500));
        Assert.True(registry.IsApproved(-500));
        Assert.True(registry.IsConfigured(-500));
    }

    [Fact]
    public void A_Declined_Id_Wins_Over_The_Allowlist()
    {
        using var dir = new TempDirectory();
        var path = dir.File("appsettings.local.json");
        File.WriteAllText(path, """{ "Telegram": { "DeniedChatIds": [-500] } }""");

        var settings = new AppSettings { Telegram = new TelegramSettings { AllowedChatIds = [-500] } };
        var registry = new ChatRegistry(path, settings, NullLogger<ChatRegistry>.Instance);

        Assert.False(registry.IsApproved(-500));
        Assert.True(registry.IsDenied(-500));
    }

    [Fact]
    public void A_Broken_Settings_File_Starts_Empty_Instead_Of_Throwing()
    {
        using var dir = new TempDirectory();
        var path = dir.File("appsettings.local.json");
        File.WriteAllText(path, "{ this is not json");

        var registry = new ChatRegistry(path, new AppSettings(), NullLogger<ChatRegistry>.Instance);

        Assert.Empty(registry.Approved);
        Assert.Empty(registry.Denied);
    }

    [Fact]
    public void The_Settings_File_Is_Created_Below_The_Directory()
    {
        using var dir = new TempDirectory();
        var path = dir.File("nested/appsettings.local.json");

        new ChatRegistry(path, new AppSettings(), NullLogger<ChatRegistry>.Instance).Approve(Record(-100));

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void The_Versioned_Appsettings_Json_Is_Never_Written()
    {
        using var dir = new TempDirectory();
        var path = dir.File("appsettings.json");

        new ChatRegistry(path, new AppSettings(), NullLogger<ChatRegistry>.Instance).Approve(Record(-100));

        Assert.False(File.Exists(path));
    }
}
