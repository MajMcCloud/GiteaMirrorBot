using GiteaMirrorBot.Core.Configuration;
using GiteaMirrorBot.Core.Gitea;
using GiteaMirrorBot.Telegram;
using GiteaMirrorBot.Telegram.Discovery;
using Spectre.Console;
using Spectre.Console.Rendering;
using Telegram.Bot.Types.Enums;

namespace GiteaMirrorBot.Setup;

/// <summary>
/// SA-08 – the first-start assistant. It asks for the credentials, checks them against the real
/// APIs, listens for chats that write to the bot and finally writes everything into
/// <c>appsettings.local.json</c>. Aborted runs store nothing half-finished.
/// </summary>
public sealed class SetupWizard
{
    private readonly string _configPath;
    private readonly AppSettings _existing;

    public SetupWizard(string configPath, AppSettings? existing = null)
    {
        _configPath = configPath;
        _existing = existing ?? new AppSettings();
    }

    /// <summary>The configuration to write, or null when the user aborted.</summary>
    public async Task<SetupConfig?> RunAsync()
    {
        if (Console.IsInputRedirected)
        {
            AnsiConsole.MarkupLine("[red]The assistant needs a console; stdin is redirected.[/]");
            AnsiConsole.MarkupLine("[dim]Configure appsettings.local.json by hand instead.[/]");
            return null;
        }

        try
        {
            return await RunCoreAsync();
        }
        catch (OperationCanceledException)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine("[yellow]Aborted – nothing was saved.[/]");
            return null;
        }
    }

    private async Task<SetupConfig?> RunCoreAsync()
    {
        WriteBanner();

        var instance = AskInstanceName();

        var token = await AskTelegramTokenAsync();
        if (token is null)
            return null;

        // The listener stays alive until the target chat is chosen (a late code still counts) and is
        // also used for the welcome message, so it is stopped only when the assistant is done.
        var discovery = await DiscoverChatsAsync(token);
        if (discovery is null)
            return null;

        try
        {
            if (discovery.Chats.Count == 0)
                return null;

            var target = await AskTargetChatAsync(discovery);
            var admins = AskAdminChats(discovery.Chats);
            var released = AskReleasedChats(discovery.Chats, target.ChatId, admins);
            var gitea = await AskGiteaAsync();
            if (gitea is null)
                return null;

            var approval = AskApproval(admins.Count > 0);
            var urls = AnsiConsole.Ask("HTTP listen URLs", _existing.Http.Urls);

            var config = new SetupConfig
            {
                InstanceName = instance,
                TelegramApiKey = token,
                GroupId = target.ChatId,
                TopicId = target.TopicId,
                AdminChatIds = admins,
                AllowedChatIds = AllowedChats(target.ChatId, admins, released),
                ApprovalEnabled = approval,
                GiteaBaseUrl = gitea.Value.BaseUrl,
                GiteaApiKey = gitea.Value.ApiKey,
                HttpUrls = urls
            };

            WriteSummary(config);

            if (!AnsiConsole.Confirm($"Write this to [bold]{Markup.Escape(Path.GetFileName(_configPath))}[/]?", true))
            {
                AnsiConsole.MarkupLine("[yellow]Cancelled – nothing was saved.[/]");
                return null;
            }

            ConfigWriter.Write(_configPath, config);
            AnsiConsole.MarkupLine($"[green]Saved:[/] {Markup.Escape(_configPath)}");

            await AnnounceSetupAsync(discovery, config);

            return config;
        }
        finally
        {
            await discovery.StopAsync();
        }
    }

    /// <summary>Two blank lines before every step header – the console gets crowded quickly.</summary>
    private static void WriteRule(string title)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule($"[bold]{title}[/]").LeftJustified());
    }

    // ------------------------------------------------------------------ step 1

    private void WriteBanner()
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new FigletText("GiteaMirrorBot").Color(Color.DeepSkyBlue1));
        AnsiConsole.Write(new Panel(new Markup(
            "[bold]First-start assistant[/] – the configuration is incomplete.\n" +
            "The assistant asks for the credentials, checks them and finds out which chats\n" +
            "are supposed to use the bot. Nothing is written until you confirm at the end."))
        {
            Border = BoxBorder.Rounded,
            Padding = new Padding(1, 0, 1, 0)
        });
        AnsiConsole.WriteLine();
    }

    private string AskInstanceName()
    {
        WriteRule("1/4  Instance name");
        AnsiConsole.MarkupLine("A name for [bold]this[/] installation, shown in the welcome and status");
        AnsiConsole.MarkupLine("messages. Helpful when several mirror instances are in the same group.");
        AnsiConsole.MarkupLine($"Example: [italic]Floh's repo-archive[/]");

        var name = AnsiConsole.Ask("Instance name", _existing.Instance.Name);
        return string.IsNullOrWhiteSpace(name) ? InstanceSettings.DefaultName : name.Trim();
    }

    // ------------------------------------------------------------------ step 2

    private async Task<string?> AskTelegramTokenAsync()
    {
        WriteRule("2/4  Telegram bot token");
        AnsiConsole.MarkupLine("Create one with [bold]@BotFather[/] ([italic]/newbot[/]) if you have not done so yet.");

        var existing = TelegramSettings.IsSet(_existing.Telegram.ApiKey) ? _existing.Telegram.ApiKey : null;
        if (!string.IsNullOrWhiteSpace(existing))
            AnsiConsole.MarkupLine($"[dim]A token is already configured ({Mask(existing)}) – press Enter to keep it.[/]");

        while (true)
        {
            var token = SecretPrompt.Read("Bot token");

            if (string.IsNullOrEmpty(token) && !string.IsNullOrWhiteSpace(existing))
                token = existing;

            if (string.IsNullOrEmpty(token))
            {
                AnsiConsole.MarkupLine("[red]No token entered.[/]");
                continue;
            }

            AnsiConsole.MarkupLine("[dim]Checking the token with getMe…[/]");
            var result = await AnsiConsole.Status().StartAsync("Contacting Telegram…",
                async ctx => await BotTokenValidator.ValidateAsync(token));

            if (result.IsValid)
            {
                AnsiConsole.MarkupLine($"[green]✓[/] {Markup.Escape(result.Message!)}");
                return token;
            }

            AnsiConsole.MarkupLine($"[red]✗[/] {Markup.Escape(result.Message!)}");

            if (result.IsTransient && AnsiConsole.Confirm("Telegram is unreachable. Try again?", true))
                continue;

            if (!AnsiConsole.Confirm("Enter another token?", true))
                return null;
        }
    }

    // ------------------------------------------------------------------ step 3

    private async Task<ChatDiscovery?> DiscoverChatsAsync(string token)
    {
        WriteRule("3/4  Chats that should use the bot");

        AnsiConsole.Write(new Panel(new Markup(
            "Now write a message to the bot from [bold]every chat[/] that belongs to it:\n" +
            "  • a [bold]private chat[/] → later receives approval questions\n" +
            "  • a [bold]group[/] or a [bold]forum topic[/] → the bot posts backups there\n\n" +
            "The group is easiest: send the [bold]4-digit code[/] shown below into the desired\n" +
            "group/topic – the bot then knows the chat [italic]and[/] the topic automatically\n" +
            "(a topic only exists in groups, a private chat needs none)."))
        {
            Border = BoxBorder.Rounded
        });

        var discovery = new ChatDiscovery(token);
        var start = await discovery.StartAsync();

        if (!start.IsValid)
        {
            AnsiConsole.MarkupLine($"[red]✗[/] {Markup.Escape(start.Message!)}");
            return null;
        }

        AnsiConsole.MarkupLine($"Post [bold white on navy]{discovery.Code}[/] into the target group/topic.");
        AnsiConsole.MarkupLine("[dim]Listening… [/]press [bold]Enter[/] when everything arrived, [bold]q[/] to abort.");

        using var stop = new CancellationTokenSource();
        var render = RenderDiscoveryAsync(discovery, stop.Token);

        var aborted = false;

        while (!Console.IsInputRedirected)
        {
            var key = Console.ReadKey(intercept: true);

            if (key.Key is ConsoleKey.Q or ConsoleKey.Escape)
            {
                aborted = true;
                break;
            }

            if (key.Key != ConsoleKey.Enter)
                continue;

            if (discovery.Chats.Count == 0)
            {
                AnsiConsole.MarkupLine("[yellow]No chat has written to the bot yet – keep waiting or press q.[/]");
                continue;
            }

            break;
        }

        stop.Cancel();
        await render;

        if (aborted)
        {
            await discovery.StopAsync();
            AnsiConsole.MarkupLine("[yellow]Aborted – nothing was saved.[/]");
            return null;
        }

        AnsiConsole.MarkupLine($"[green]✓[/] {discovery.Chats.Count} chat(s) recorded, {discovery.MessageCount} message(s) seen.");
        AnsiConsole.MarkupLine("[dim]The listener keeps running – a code posted later is still recognised[/]");
        AnsiConsole.MarkupLine("[dim]until the target chat is chosen.[/]");
        AnsiConsole.WriteLine();

        return discovery;
    }

    private static async Task RenderDiscoveryAsync(ChatDiscovery discovery, CancellationToken stop)
    {
        var live = AnsiConsole.Live(BuildDiscoveryView(discovery));
        live.AutoClear = false;
        live.Overflow = VerticalOverflow.Ellipsis;

        await live.StartAsync(async ctx =>
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(500);

                if (stop.IsCancellationRequested)
                    break;

                ctx.UpdateTarget(BuildDiscoveryView(discovery));
                ctx.Refresh();
            }
        });
    }

    private static IRenderable BuildDiscoveryView(ChatDiscovery discovery)
    {
        var chats = discovery.Chats;

        var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn("Chat id")
            .AddColumn("Type")
            .AddColumn("Name")
            .AddColumn("First seen")
            .AddColumn("Last message");

        foreach (var chat in chats)
        {
            var name = Markup.Escape(chat.DisplayName) + (chat.CodeMatched ? " [white on green] code ✓ [/]" : null);

            table.AddRow(
                Markup.Escape(chat.ChatId.ToString()),
                chat.KindLabel,
                name,
                chat.FirstSeenUtc.ToLocalTime().ToString("HH:mm:ss"),
                Markup.Escape(chat.LastMessage));
        }

        if (chats.Count == 0)
            table.AddRow("[dim]–[/]", "[dim]–[/]", "[dim]waiting for the first message…[/]", "[dim]–[/]", "[dim]–[/]");

        var groups = chats.Count(c => !c.IsPrivate);
        var privates = chats.Count(c => c.IsPrivate);

        var summary = new Markup(
            $"Groups: [bold]{groups}[/]   private chats: [bold]{privates}[/]   " +
            $"(at least one chat of any type is required)");

        return new Rows(table, summary);
    }

    private async Task<(long ChatId, int TopicId)> AskTargetChatAsync(ChatDiscovery discovery)
    {
        WriteRule("Target chat");
        AnsiConsole.MarkupLine("In which chat or topic should the bot post its questions and the");
        AnsiConsole.MarkupLine("Gitea Mirror notifications?");

        // The listener is still running, so a code posted late still identifies chat and topic.
        var matched = discovery.CodeMatch ?? await WaitForCodeAsync(discovery);
        DiscoveredChat chosen;

        if (matched is not null)
        {
            AnsiConsole.MarkupLine(
                $"The code [bold]{discovery.Code}[/] was posted in " +
                $"[bold]{Markup.Escape(matched.DisplayName)}[/] " +
                $"(chat [bold]{matched.ChatId}[/]" +
                (matched.IsPrivate ? string.Empty
                 : matched.CodeTopic > 0 ? $", topic [bold]{matched.CodeTopic}[/]" : ", topic [bold]0[/]") + ").");

            chosen = AnsiConsole.Confirm("Use that chat as the target?", true)
                ? matched
                : PickChat(discovery.Chats);
        }
        else
        {
            AnsiConsole.MarkupLine("[dim]No chat posted the code – pick the target from the list.[/]");
            chosen = PickChat(discovery.Chats);
        }

        // Topics only exist in groups – a private chat never gets a topic id.
        if (chosen.IsPrivate)
        {
            AnsiConsole.MarkupLine("[dim]Private chat – topics do not apply here.[/]");
            return (chosen.ChatId, 0);
        }

        // Read the record again: the code may have arrived while the target was being picked.
        var current = discovery.Latest(chosen.ChatId) ?? chosen;

        // A posted code answers the topic question as well – chat and topic are both known then.
        if (current.CodeMatched)
            return (chosen.ChatId, TakeCodeTopic(current));

        if (current.ThreadId is > 0 &&
            AnsiConsole.Confirm($"Use topic [bold]{current.ThreadId}[/] (the topic of the last message)?", true))
            return (chosen.ChatId, current.ThreadId.Value);

        // Last chance to skip the id: post the code into the topic instead of typing its number.
        var late = await WaitForCodeAsync(discovery, chosen.ChatId);
        if (late is not null && late.CodeMatched)
            return (chosen.ChatId, TakeCodeTopic(late));

        AnsiConsole.MarkupLine("[dim]No code posted in this chat – a normal group and the General topic are both 0.[/]");
        var previous = _existing.Telegram.TopicId;
        var topic = AnsiConsole.Ask(
            previous > 0
                ? $"Topic id (0 = General topic, previous setup: {previous})"
                : "Topic id (0 = General topic, just press Enter)",
            0);

        return (chosen.ChatId, topic);
    }

    /// <summary>
    /// The topic selected by the code: the forum topic it was written in, or 0 for a normal group
    /// and for the General topic. Nothing is asked – the code already carries the answer.
    /// </summary>
    private static int TakeCodeTopic(DiscoveredChat chat)
    {
        var topic = chat.CodeTopic;

        AnsiConsole.MarkupLine(topic > 0
            ? $"[green]✓[/] Code posted in topic [bold]{topic}[/]."
            : "[green]✓[/] Code posted outside a forum topic – using topic [bold]0[/].");

        return topic;
    }

    /// <summary>
    /// Waits for the 4-digit code while the listener keeps polling. Enter or q ends the wait, so a
    /// late code never blocks the assistant. With <paramref name="chatId"/> only a code posted in
    /// that chat counts – used to find the topic of an already chosen group.
    /// </summary>
    private static async Task<DiscoveredChat?> WaitForCodeAsync(
        ChatDiscovery discovery, long? chatId = null, int seconds = 90)
    {
        AnsiConsole.MarkupLine(
            $"Still listening: post [bold white on navy]{discovery.Code}[/] into " +
            (chatId is null ? "the target group/topic" : $"chat [bold]{chatId}[/]") +
            ", or press [bold]Enter[/] to continue without it.");

        var deadline = DateTime.UtcNow.AddSeconds(seconds);

        while (true)
        {
            var match = chatId is null
                ? discovery.CodeMatch
                : discovery.Latest(chatId.Value) is { CodeMatched: true } chat ? chat : null;

            if (match is not null)
                return match;

            if (DateTime.UtcNow >= deadline)
                return null;

            if (!Console.IsInputRedirected && Console.KeyAvailable)
            {
                var key = Console.ReadKey(intercept: true);
                if (key.Key is ConsoleKey.Enter or ConsoleKey.Q or ConsoleKey.Escape)
                    return null;
            }

            await Task.Delay(250);
        }
    }

    private static DiscoveredChat PickChat(IReadOnlyList<DiscoveredChat> chats)
        => AnsiConsole.Prompt(new SelectionPrompt<DiscoveredChat>()
            .Title("Target chat")
            .AddChoices(chats)
            .UseConverter(c => $"{Markup.Escape(c.DisplayName)}  [dim]{c.ChatId} / {c.KindLabel}[/]"
                                + (c.CodeMatched ? " [white on green] code ✓ [/]" : null)));

    private IReadOnlyList<long> AskAdminChats(IReadOnlyList<DiscoveredChat> chats)
    {
        WriteRule("Admin chats");
        AnsiConsole.MarkupLine("Admins receive a question whenever an unknown chat contacts the bot and");
        AnsiConsole.MarkupLine("can allow or deny it with a button. Only private chats can be selected.");

        var candidates = chats.Where(c => c.IsPrivate).ToList();

        if (candidates.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No private chat was found – approval questions need at least one.[/]");
            return [];
        }

        var selected = AnsiConsole.Prompt(new MultiSelectionPrompt<DiscoveredChat>()
            .Title("Chats that may decide")
            .NotRequired()
            .PageSize(10)
            .AddChoices(candidates)
            .UseConverter(c => $"{Markup.Escape(c.DisplayName)}  [dim]{c.ChatId}[/]")
            .Select(candidates[0]));

        return selected.Select(c => c.ChatId).ToArray();
    }

    /// <summary>
    /// SA-03 – every discovered chat can be released during the setup. The ids land in
    /// <c>Telegram:AllowedChatIds</c>, so those chats never need an approval question later on.
    /// </summary>
    private IReadOnlyList<long> AskReleasedChats(IReadOnlyList<DiscoveredChat> chats, long targetId, IReadOnlyList<long> admins)
    {
        WriteRule("Released chats");
        AnsiConsole.MarkupLine("These chats may use the bot right away; their ids are stored in [bold]Telegram:AllowedChatIds[/].");
        AnsiConsole.MarkupLine("Anything left out stays unknown and has to be approved by an admin the first time it writes.");

        var candidates = chats
            .Where(c => c.ChatId != targetId && !admins.Contains(c.ChatId))
            .GroupBy(c => c.ChatId)
            .Select(g => g.First())
            .ToList();

        if (candidates.Count == 0)
        {
            AnsiConsole.MarkupLine("[dim]Nothing to select – the target chat and the admin chats are always released.[/]");
            return [];
        }

        var prompt = new MultiSelectionPrompt<DiscoveredChat>()
            .Title("Chats that may use the bot")
            .NotRequired()
            .PageSize(10)
            .AddChoices(candidates)
            .UseConverter(c => $"{Markup.Escape(c.DisplayName)}  [dim]{c.ChatId} / {c.KindLabel}[/]");

        foreach (var candidate in candidates)
            prompt.Select(candidate);

        return AnsiConsole.Prompt(prompt).Select(c => c.ChatId).ToArray();
    }

    /// <summary>
    /// Target chat, admin chats, the released selection and everything an earlier run already
    /// approved – the writer replaces the whole array, so nothing may be dropped here.
    /// </summary>
    private IReadOnlyList<long> AllowedChats(long targetId, IReadOnlyList<long> admins, IReadOnlyList<long> released)
        => new[] { targetId }
            .Concat(admins)
            .Concat(released)
            .Concat(_existing.Telegram.AllowedChatIds)
            .Where(id => id != 0)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

    private static bool AskApproval(bool hasAdminChat)
    {
        WriteRule("New chats");

        if (!hasAdminChat)
        {
            AnsiConsole.MarkupLine("[yellow]Without an admin chat the bot cannot ask anyone.[/]");
            AnsiConsole.MarkupLine("Unknown chats will be ignored silently (stealth mode).");
            return false;
        }

        return AnsiConsole.Confirm(
            "Ask the admins whenever a new chat contacts the bot? (No = stealth mode, the chat gets no answer)",
            true);
    }

    // ------------------------------------------------------------------ step 4

    private async Task<(string BaseUrl, string ApiKey)?> AskGiteaAsync()
    {
        WriteRule("4/4  Gitea Mirror");
        AnsiConsole.MarkupLine("URL of Gitea Mirror (https://github.com/RayLabsHQ/gitea-mirror) – not of Gitea itself.");

        var knownUrl = _existing.Gitea.BaseUrl;
        var baseUrl = string.IsNullOrWhiteSpace(knownUrl) || knownUrl.Trim() == GiteaSettings.ExampleBaseUrl
            ? AnsiConsole.Ask<string>("Gitea Mirror URL")
            : AnsiConsole.Ask("Gitea Mirror URL", knownUrl);

        var existingKey = GiteaSettings.IsSet(_existing.Gitea.ApiKey) ? _existing.Gitea.ApiKey : null;
        if (!string.IsNullOrWhiteSpace(existingKey))
            AnsiConsole.MarkupLine($"[dim]An API key is already configured ({Mask(existingKey)}) – press Enter to keep it.[/]");

        while (true)
        {
            var apiKey = SecretPrompt.Read("Gitea Mirror API key");

            if (string.IsNullOrEmpty(apiKey) && !string.IsNullOrWhiteSpace(existingKey))
                apiKey = existingKey;

            if (string.IsNullOrEmpty(apiKey))
            {
                AnsiConsole.MarkupLine("[red]No key entered.[/]");
                continue;
            }

            var result = await AnsiConsole.Status()
                .StartAsync("Checking the key against Gitea Mirror…",
                    async ctx => await GiteaKeyValidator.ValidateAsync(baseUrl, apiKey));

            if (result.IsValid)
            {
                AnsiConsole.MarkupLine($"[green]✓[/] {Markup.Escape(result.Message!)}");
                return (baseUrl, apiKey);
            }

            AnsiConsole.MarkupLine($"[red]✗[/] {Markup.Escape(result.Message!)}");

            if (result.IsTransient && AnsiConsole.Confirm("Gitea Mirror is unreachable. Try again?", true))
                continue;

            if (!AnsiConsole.Confirm("Enter another key?", true))
                return null;
        }
    }

    // ------------------------------------------------------------------ welcome message

    /// <summary>
    /// Once the settings are on disk, every released chat gets a short hello. The discovery bot is
    /// still connected at this moment, so no second polling instance is needed. A chat that blocked
    /// the bot is reported and skipped – the saved configuration stays as it is.
    /// </summary>
    private static async Task AnnounceSetupAsync(ChatDiscovery discovery, SetupConfig config)
    {
        WriteRule("Welcome message");

        var chats = config.AllowedChatIds;
        if (chats.Count == 0)
        {
            AnsiConsole.MarkupLine("[dim]No released chats – nothing to announce.[/]");
            return;
        }

        AnsiConsole.MarkupLine($"Sends a short \"setup finished\" note to [bold]{chats.Count}[/] released chat(s).");

        if (discovery.Bot is null || !AnsiConsole.Confirm("Notify the released chats now?", true))
        {
            AnsiConsole.MarkupLine("[dim]Skipped – the chats get no message.[/]");
            return;
        }

        var sender = new TopicSender();
        sender.Attach(discovery.Bot);

        var reached = 0;

        foreach (var chatId in chats)
        {
            var text = BuildWelcomeText(config.InstanceName, isAdmin: config.AdminChatIds.Contains(chatId));

            // The topic id is only used when the chat is the target group/topic. Private chats have no topic.
            int? thread_id = null;
            if (chatId == config.GroupId)
                thread_id = config.TopicId;

            try
            {
                await sender.SendAsync(chatId, thread_id, text, parseMode: ParseMode.Html, silent: true);
                reached++;
                AnsiConsole.MarkupLine($"[green]✓[/] {chatId}");
            }
            catch (Exception ex)
            {
                AnsiConsole.MarkupLine($"[yellow]✗[/] {chatId}: {Markup.Escape(ex.Message)}");
            }
        }

        AnsiConsole.MarkupLine($"[dim]{reached} of {chats.Count} chat(s) reached.[/]");
    }

    private static string BuildWelcomeText(string instanceName, bool isAdmin)
        => $"<b>{Html.Escape(instanceName)} is ready</b>" + Environment.NewLine +
           Environment.NewLine +
           "The setup is finished and this chat is released – you can use the bot right away." + Environment.NewLine +
           "Send a GitHub link and I will ask before the backup is queued." +
           (isAdmin
               ? Environment.NewLine + Environment.NewLine +
                 "This chat is an <b>admin chat</b>: you will be asked whenever a new chat wants to use the bot."
               : string.Empty) + Environment.NewLine +
           Environment.NewLine +
           "<i>/help lists the commands.</i>";

    // ------------------------------------------------------------------ summary

    private void WriteSummary(SetupConfig config)
    {
        var table = new Table()
            .Border(TableBorder.Square)
            .AddColumn("Setting")
            .AddColumn("Value");

        table.AddRow("Instance", Markup.Escape(config.InstanceName));
        table.AddRow("Telegram token", Mask(config.TelegramApiKey));
        table.AddRow("Target chat", config.GroupId.ToString());
        table.AddRow("Topic", TopicLabel(config));
        table.AddRow("Admin chats", config.AdminChatIds.Count == 0 ? "none" : string.Join(", ", config.AdminChatIds));
        table.AddRow("Released chats", config.AllowedChatIds.Count == 0 ? "none" : string.Join(", ", config.AllowedChatIds));
        table.AddRow("Approval", config.ApprovalEnabled ? "ask admins" : "stealth mode");
        table.AddRow("Gitea Mirror", Markup.Escape(config.GiteaBaseUrl));
        table.AddRow("Gitea Mirror key", Mask(config.GiteaApiKey));
        table.AddRow("HTTP", Markup.Escape(config.HttpUrls));

        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Panel(table)
        {
            Header = new PanelHeader("Summary"),
            Border = BoxBorder.Rounded
        });
        AnsiConsole.WriteLine();
    }

    /// <summary>Private chats have no topics, so no topic id is stored for them.</summary>
    private static string TopicLabel(SetupConfig config)
        => config.GroupId > 0 ? "not used (private chat)"
         : config.TopicId > 0 ? config.TopicId.ToString()
         : "General";

    private static string Mask(string value)
        => value.Length <= 8
            ? new string('•', value.Length)
            : value[..6] + "…" + value[^4..];
}
