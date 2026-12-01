using System.Text;

namespace Estoq.Core.Receipts;

/// <summary>Monospace text helpers for receipt lines. Every character counts as one column.</summary>
public static class ReceiptText
{
    /// <summary>Word-wraps to <paramref name="width"/> columns; a word longer than a line is cut. Empty text gives no lines.</summary>
    public static IReadOnlyList<string> Wrap(string? text, int width)
    {
        var lines = new List<string>();
        var current = new StringBuilder();
        foreach (var word in (text ?? string.Empty).Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var rest = word;
            while (rest.Length > width)
            {
                if (current.Length > 0)
                {
                    lines.Add(current.ToString());
                    current.Clear();
                }

                lines.Add(rest[..width]);
                rest = rest[width..];
            }

            if (current.Length > 0 && current.Length + 1 + rest.Length > width)
            {
                lines.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(rest);
        }

        if (current.Length > 0)
        {
            lines.Add(current.ToString());
        }

        return lines;
    }

    /// <summary>
    /// Left text and right text on one line, padded with spaces. When they do not fit together, the left text is wrapped and
    /// the right text goes right-aligned on a last line of its own, so nothing is ever cut.
    /// </summary>
    public static IReadOnlyList<string> Columns(string left, string right, int width)
    {
        if (left.Length + 1 + right.Length <= width)
        {
            return [left + new string(' ', width - left.Length - right.Length) + right];
        }

        var lines = new List<string>(Wrap(left, width));
        if (lines.Count > 0 && lines[^1].Length + 1 + right.Length <= width)
        {
            var last = lines[^1];
            lines[^1] = last + new string(' ', width - last.Length - right.Length) + right;
            return lines;
        }

        lines.Add(new string(' ', Math.Max(0, width - right.Length)) + right);
        return lines;
    }

    /// <summary>Pads text with spaces on both sides; used by the text preview for centered lines.</summary>
    public static string Center(string text, int width)
    {
        var left = Math.Max(0, (width - text.Length) / 2);
        return new string(' ', left) + text;
    }

    /// <summary>"MAISON VERA" as "M A I S O N   V E R A": letters one space apart, words three apart.</summary>
    public static string LetterSpace(string text) =>
        string.Join("   ", text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => string.Join(' ', word.ToCharArray())));

    public static string Rule(char character, int width) => new(character, width);
}
