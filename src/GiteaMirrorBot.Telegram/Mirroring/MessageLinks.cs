using GiteaMirrorBot.Core.GitHub;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;

namespace GiteaMirrorBot.Telegram.Mirroring;

/// <summary>
/// Collects the GitHub links of a Telegram message. The parsing itself is done by
/// <see cref="GitHubLinkAnalyzer"/>; this class only knows where links hide in a message.
/// </summary>
public static class MessageLinks
{
    /// <summary>
    /// Extracts every GitHub link of a message – from entities (Url/TextUrl) and from raw
    /// text – without duplicates, in order of first appearance.
    /// </summary>
    public static IReadOnlyList<GitHubLink> Extract(Message? message)
    {
        if (message is null)
            return [];

        var candidates = new List<string>();

        // 1.) Entities are more reliable than regex (handles markdown links, @mentions, ...).
        var entities = message.Entities;
        if (entities is not null && entities.Length > 0)
        {
            foreach (var entity in entities)
            {
                if (entity.Type is not (MessageEntityType.Url or MessageEntityType.TextLink))
                    continue;

                var raw = entity.Type == MessageEntityType.TextLink
                    ? entity.Url
                    : GetEntityText(message.Text, entity);

                if (!string.IsNullOrWhiteSpace(raw))
                    candidates.Add(raw.Trim());
            }
        }

        // 2.) Cover the raw text (links without an entity, e.g. "github.com/a/b" or code snippets).
        //     The analyzer scans it with the same pattern, so the whole text can be handed over.
        if (!string.IsNullOrWhiteSpace(message.Text))
            candidates.Add(message.Text);

        return GitHubLinkAnalyzer.ExtractFromText(string.Join("\n", candidates));
    }

    private static string? GetEntityText(string? text, MessageEntity entity)
    {
        if (string.IsNullOrEmpty(text) || entity.Offset < 0)
            return null;

        var start = Math.Min(entity.Offset, text.Length);
        var end = Math.Min(start + Math.Max(entity.Length, 0), text.Length);

        return start >= end ? null : text[start..end];
    }
}
