using System.Text;
using GiteaMirrorBot.Core.Chats;
using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Telegram;
using GiteaMirrorBot.Telegram.Chats;
using GiteaMirrorBot.Telegram.Forms;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace GiteaMirrorBot.Tests;

public class ChatApprovalStoreTests
{
    private static ChatApprovalRequest Request(long chatId, string title = "")
        => new()
        {
            Id = ChatApprovalStore.NewId(),
            ChatId = chatId,
            ChatType = "group",
            Title = title
        };

    [Fact]
    public void Ids_Are_Unique_And_Short_Enough_For_Callback_Data()
    {
        var ids = Enumerable.Range(0, 500).Select(_ => ChatApprovalStore.NewId()).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.Equal(12, id.Length));

        Assert.True(Encoding.UTF8.GetByteCount(ChatApprovalService.ApprovePrefix + ids[0]) <= 64);
        Assert.True(Encoding.UTF8.GetByteCount(ChatApprovalService.DenyPrefix + ids[0]) <= 64);
    }

    [Fact]
    public void ForChat_Finds_The_Open_Question_Of_A_Chat()
    {
        var store = new ChatApprovalStore();
        var request = store.Add(Request(-100));

        Assert.Same(request, store.ForChat(-100));
        Assert.Null(store.ForChat(-200));
    }

    [Fact]
    public void Find_And_Remove_Tolerate_Missing_Ids()
    {
        var store = new ChatApprovalStore();
        var request = store.Add(Request(-100));

        Assert.Null(store.Find(null));
        Assert.Null(store.Find("nope"));
        Assert.Null(store.Remove(""));

        Assert.Same(request, store.Remove(request.Id));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Prune_Drops_Questions_Nobody_Answered()
    {
        var store = new ChatApprovalStore();
        store.Add(Request(-100));
        store.Add(Request(-200));

        Assert.Equal(2, store.Prune(TimeSpan.FromMinutes(-1)));
        Assert.Empty(store.Open());
    }

    [Fact]
    public void Fresh_Questions_Stay_Open()
    {
        var store = new ChatApprovalStore();
        store.Add(Request(-100));

        Assert.Equal(0, store.Prune(ChatApprovalService.RequestLifetime));
        Assert.Single(store.Open());
    }

    [Fact]
    public void DisplayName_Prefers_Title_Then_Username_Then_The_Chat_Id()
    {
        Assert.Equal("Repo team", Request(-100, "Repo team").DisplayName);
        Assert.Equal("@flo", new ChatApprovalRequest { Id = "x", ChatId = 7, Username = "flo" }.DisplayName);
        Assert.Equal("-100", Request(-100).DisplayName);
    }
}

/// <summary>Keeps the approval service, its registry and its store alive next to a temp state file.</summary>
internal sealed class ApprovalHarness : IDisposable
{
    private readonly TempDirectory _dir = new();

    public ChatRegistry Registry { get; }
    public ChatApprovalStore Store { get; }
    public ChatApprovalService Service { get; }
    public ChatAccessPolicy Policy { get; }

    public const long AdminChat = 555000111;
    public const long SecondAdminChat = 555000222;
    public const long OutsiderChat = 777000333;

    public ApprovalHarness(bool approvalEnabled = true, bool withAdmins = true)
    {
        var settings = new AppSettings
        {
            Instance = new InstanceSettings { Name = "Floh's repo-archive" },
            Telegram = new TelegramSettings
            {
                ApiKey = "123:TEST",
                GroupId = -1001234567890,
                AdminChatIds = withAdmins ? [AdminChat, SecondAdminChat] : Array.Empty<long>(),
                ApprovalEnabled = approvalEnabled
            }
        };

        Registry = new ChatRegistry(_dir.File("appsettings.local.json"), settings, NullLogger<ChatRegistry>.Instance);
        Store = new ChatApprovalStore();

        // The sender stays unattached: sending is not the point of these tests, and the service
        // has to cope with a failing send anyway.
        Service = new ChatApprovalService(
            new TopicSender(), Registry, Store, settings, NullLogger<ChatApprovalService>.Instance);

        Policy = new ChatAccessPolicy(settings, Registry);
    }

    public string File(string name) => _dir.File(name);

    public void Dispose() => _dir.Dispose();
}

public class ChatApprovalServiceTests
{
    [Fact]
    public void Approval_Is_Only_Enabled_With_Switch_And_Admin_Chat()
    {
        using var disabled = new ApprovalHarness(approvalEnabled: false);
        using var noAdmins = new ApprovalHarness(withAdmins: false);
        using var enabled = new ApprovalHarness();

        Assert.False(disabled.Service.IsEnabled);
        Assert.False(noAdmins.Service.IsEnabled);
        Assert.True(enabled.Service.IsEnabled);
    }

    [Fact]
    public async Task Stealth_Mode_Asks_Nothing_And_Reports_Nothing()
    {
        using var harness = new ApprovalHarness(approvalEnabled: false);

        var request = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);

        Assert.Null(request);
        Assert.Equal(0, harness.Store.Count);
        Assert.False(harness.Registry.IsApproved(-999));
    }

    [Fact]
    public async Task Without_Admin_Chat_No_Question_Is_Asked()
    {
        using var harness = new ApprovalHarness(withAdmins: false);

        Assert.Null(await harness.Service.RequestAsync(-999, "group", "New group", string.Empty));
        Assert.Equal(0, harness.Store.Count);
    }

    [Fact]
    public async Task A_Chat_Can_Have_Only_One_Open_Question()
    {
        using var harness = new ApprovalHarness();

        var first = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);
        var second = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);

        Assert.NotNull(first);
        Assert.Null(second);
        Assert.Equal(1, harness.Store.Count);
    }

    [Fact]
    public async Task An_Admin_Approval_Releases_The_Chat()
    {
        using var harness = new ApprovalHarness();
        var request = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);

        var result = await harness.Service.HandleCallbackAsync(
            ChatApprovalService.ApprovePrefix + request!.Id, ApprovalHarness.AdminChat);

        Assert.Equal(ApprovalResult.Accepted, result);
        Assert.True(harness.Registry.IsApproved(-999));
        Assert.Equal(0, harness.Store.Count);
        Assert.Equal(ChatAccessPolicy.Access.ApprovedChat, harness.Policy.Decide(-999));
        Assert.True(harness.Policy.IsAllowed(-999));
    }

    [Fact]
    public async Task An_Admin_Rejection_Blocks_The_Chat()
    {
        using var harness = new ApprovalHarness();
        var request = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);

        var result = await harness.Service.HandleCallbackAsync(
            ChatApprovalService.DenyPrefix + request!.Id, ApprovalHarness.SecondAdminChat);

        Assert.Equal(ApprovalResult.Accepted, result);
        Assert.True(harness.Registry.IsDenied(-999));
        Assert.False(harness.Registry.IsApproved(-999));
        Assert.Equal(ChatAccessPolicy.Access.DeniedChat, harness.Policy.Decide(-999));
    }

    [Fact]
    public async Task Only_Admin_Chats_May_Decide()
    {
        using var harness = new ApprovalHarness();
        var request = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);

        var result = await harness.Service.HandleCallbackAsync(
            ChatApprovalService.ApprovePrefix + request!.Id, ApprovalHarness.OutsiderChat);

        Assert.Equal(ApprovalResult.NotAdmin, result);
        Assert.False(harness.Registry.IsApproved(-999));
        Assert.NotNull(harness.Store.Find(request.Id));
    }

    [Fact]
    public async Task Foreign_Or_Expired_Callback_Data_Is_Ignored()
    {
        using var harness = new ApprovalHarness();
        var request = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);

        Assert.Equal(ApprovalResult.NotOpen,
            await harness.Service.HandleCallbackAsync(GroupWatchForm.ConfirmPrefix + request!.Id, ApprovalHarness.AdminChat));
        Assert.Equal(ApprovalResult.NotOpen,
            await harness.Service.HandleCallbackAsync(ChatApprovalService.ApprovePrefix + "0123456789ab", ApprovalHarness.AdminChat));
        Assert.Equal(ApprovalResult.NotOpen,
            await harness.Service.HandleCallbackAsync(string.Empty, ApprovalHarness.AdminChat));
    }

    [Fact]
    public async Task The_Second_Admin_To_Click_Learns_That_It_Is_Decided()
    {
        using var harness = new ApprovalHarness();
        var request = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);

        await harness.Service.HandleCallbackAsync(
            ChatApprovalService.ApprovePrefix + request!.Id, ApprovalHarness.AdminChat);

        var second = await harness.Service.HandleCallbackAsync(
            ChatApprovalService.ApprovePrefix + request.Id, ApprovalHarness.SecondAdminChat);

        Assert.Equal(ApprovalResult.NotOpen, second);
        Assert.True(harness.Registry.IsApproved(-999));
    }

    [Fact]
    public async Task A_New_Question_Is_Possible_After_The_Old_One_Expired()
    {
        using var harness = new ApprovalHarness();
        var first = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);

        harness.Store.Prune(TimeSpan.FromMinutes(-1));

        var second = await harness.Service.RequestAsync(-999, "group", "New group", string.Empty);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact]
    public void Open_Lists_The_Questions_For_The_Pending_Command()
    {
        using var harness = new ApprovalHarness();
        harness.Store.Add(new ChatApprovalRequest { Id = ChatApprovalStore.NewId(), ChatId = -999, Title = "New" });

        Assert.Single(harness.Service.Open());
    }
}
