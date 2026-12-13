namespace GiteaMirrorBot.Core.Common;

/// <summary>
/// Outcome of a credential check (SA-06). <see cref="IsTransient"/> marks a failure that is not
/// the fault of the key itself – the setup wizard then offers to retry instead of asking for a
/// new key.
/// </summary>
public sealed record ValidationResult(bool IsValid, string? Message = null, bool IsTransient = false)
{
    public static ValidationResult Ok(string message) => new(true, message);
    public static ValidationResult Fail(string message, bool transient = false) => new(false, message, transient);
}
