using System.Text.RegularExpressions;

namespace GiteaMirrorBot.Telegram.Discovery;

/// <summary>
/// SA-07b – the 4-digit code that identifies the intended target chat: the user posts it in the
/// group/topic and the bot knows which chat and topic to write to. Only honoured while the setup
/// assistant is running, never in normal operation.
/// </summary>
public static partial class SetupCode
{
    public const int Smallest = 1000;
    public const int Largest = 9999;

    [GeneratedRegex(@"\b\d{4}\b")]
    private static partial Regex FourDigits();

    public static int New() => Random.Shared.Next(Smallest, Largest + 1);

    /// <summary>The code when the message contains it, otherwise null.</summary>
    public static bool IsMatch(string? text, int code)
        => !string.IsNullOrWhiteSpace(text) && FourDigits().Matches(text).Any(m => m.Value == code.ToString());
}
