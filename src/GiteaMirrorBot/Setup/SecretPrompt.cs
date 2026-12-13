using System.Text;
using Spectre.Console;

namespace GiteaMirrorBot.Setup;

/// <summary>
/// SA-08 – console input that does not echo the secret. Falls back to a plain read when stdin is
/// redirected (CI, docker run without -it), where ReadKey would throw.
/// </summary>
public static class SecretPrompt
{
    public static string Read(string? prompt = null)
    {
        if (!string.IsNullOrWhiteSpace(prompt))
            AnsiConsole.MarkupLine($"[bold]{Markup.Escape(prompt)}[/] [dim](input is hidden)[/]");

        if (Console.IsInputRedirected)
            return (Console.ReadLine() ?? string.Empty).Trim();

        var value = new StringBuilder();

        while (true)
        {
            var key = Console.ReadKey(intercept: true);

            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    Console.WriteLine();
                    return value.ToString().Trim();

                case ConsoleKey.Escape:
                    Console.WriteLine();
                    return string.Empty;

                case ConsoleKey.Backspace:
                    if (value.Length == 0)
                        break;

                    value.Length--;
                    Console.Write("\b \b");
                    break;

                case ConsoleKey.C when key.Modifiers.HasFlag(ConsoleModifiers.Control):
                    Console.WriteLine();
                    throw new OperationCanceledException();

                default:
                    if (!char.IsControl(key.KeyChar))
                    {
                        value.Append(key.KeyChar);
                        Console.Write('•');
                    }

                    break;
            }
        }
    }
}
