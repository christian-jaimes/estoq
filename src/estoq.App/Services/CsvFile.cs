using System.Globalization;
using System.Text;

namespace Estoq.App.Services;

/// <summary>
/// Reads, appends and rewrites the development CSV tables in <c>data/</c> (the checkout's copy when run from a checkout). Every table is read fresh
/// on each call, so a hand edit of a file shows up without restarting; writes are serialised and a rewrite replaces the file in one step.
/// </summary>
internal static class CsvFile
{
    private static readonly object Gate = new();

    // Where each data folder was found (the walk up from the app folder looks for .git, so it is done once) and the parsed rows of each file,
    // reused until the file's time stamp or size changes, so a hand edit or any write still shows up at once.
    private static readonly Dictionary<string, string> Paths = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, (DateTime Stamp, long Length, List<Dictionary<string, string>> Rows)> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<Dictionary<string, string>> Read(string fileName)
    {
        var path = ResolvePath(fileName);
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return [];
        }

        lock (Cache)
        {
            if (!Cache.TryGetValue(path, out var cached) || cached.Stamp != info.LastWriteTimeUtc || cached.Length != info.Length)
            {
                cached = (info.LastWriteTimeUtc, info.Length, Parse(path));
                Cache[path] = cached;
            }

            // Callers edit the rows they get (an edit rewrites the file), so each call gets its own copies.
            return [.. cached.Rows.Select(row => new Dictionary<string, string>(row, StringComparer.OrdinalIgnoreCase))];
        }
    }

    private static List<Dictionary<string, string>> Parse(string path)
    {
        var rows = File.ReadAllLines(path);
        if (rows.Length < 2)
        {
            return [];
        }

        var headers = ParseRow(rows[0]);
        var result = new List<Dictionary<string, string>>();
        foreach (var row in rows.Skip(1).Where(row => !string.IsNullOrWhiteSpace(row)))
        {
            var values = ParseRow(row);
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < headers.Length; index++)
            {
                var header = headers[index].Trim();
                if (header.Length == 0 || fields.ContainsKey(header))
                {
                    continue;
                }

                fields.Add(header, index < values.Length ? values[index].Trim() : string.Empty);
            }

            result.Add(fields);
        }

        return result;
    }

    public static string Get(IReadOnlyDictionary<string, string> row, string column) =>
        row.TryGetValue(column, out var value) ? value : string.Empty;

    /// <summary>Appends rows after the last line, whether or not the file ends with a line break.</summary>
    public static void Append(string fileName, IReadOnlyList<string> lines)
    {
        var path = ResolvePath(fileName);
        if (lines.Count == 0 || !File.Exists(path))
        {
            return;
        }

        lock (Gate)
        {
            var text = File.ReadAllText(path);
            var prefix = text.Length == 0 || text.EndsWith('\n') ? string.Empty : Environment.NewLine;
            File.AppendAllText(path, prefix + string.Join(Environment.NewLine, lines) + Environment.NewLine);
        }
    }

    /// <summary>True when the table's file exists.</summary>
    public static bool Exists(string fileName) => File.Exists(ResolvePath(fileName));

    /// <summary>Replaces the whole file: the header, then the lines. Creates the file when it is missing.</summary>
    public static void Write(string fileName, string header, IEnumerable<string> lines)
    {
        var path = ResolvePath(fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        lock (Gate)
        {
            // Written beside the table and swapped in, so a crash never leaves half a file.
            var temporary = path + ".tmp";
            File.WriteAllLines(temporary, new[] { header }.Concat(lines));
            File.Move(temporary, path, overwrite: true);
        }
    }

    /// <summary>The timestamp format of every table except the older movement, discount and notification files: local time, sortable.</summary>
    public const string StampFormat = "yyyy-MM-dd HH:mm:ss";

    public static string Stamp(DateTime value) => value.ToString(StampFormat, CultureInfo.InvariantCulture);

    public static string Stamp(DateTimeOffset value) => Stamp(value.LocalDateTime);

    public static bool TryParseStamp(string text, out DateTime value) =>
        DateTime.TryParseExact(text, StampFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);

    /// <summary>A number with a dot and no trailing zeros, whatever the Windows region.</summary>
    public static string Number(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    public static decimal Decimal(string text) =>
        decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0m;

    public static int Integer(string text) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;

    public static bool Flag(string text, bool fallback = false) =>
        bool.TryParse(text, out var value) ? value : fallback;

    /// <summary>One CSV line from the cells, each escaped.</summary>
    public static string Line(params string[] cells) => string.Join(',', cells.Select(Escape));

    /// <summary>Quotes a cell that needs it. Line breaks become spaces, because tables are read line by line.</summary>
    public static string Escape(string value)
    {
        var text = value.ReplaceLineEndings(" ");
        return text.Contains(',') || text.Contains('"') ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }

    private static string ResolvePath(string fileName)
    {
        lock (Paths)
        {
            if (Paths.TryGetValue(fileName, out var known))
            {
                return known;
            }

            var found = FindPath(fileName);
            Paths[fileName] = found;
            return found;
        }
    }

    private static string FindPath(string fileName)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var sourcePath = Path.Combine(directory.FullName, "data", fileName);
            if ((Directory.Exists(Path.Combine(directory.FullName, ".git")) || File.Exists(Path.Combine(directory.FullName, ".git"))) && File.Exists(sourcePath))
            {
                return sourcePath;
            }
        }

        return Path.Combine(AppContext.BaseDirectory, "data", fileName);
    }

    private static string[] ParseRow(string row)
    {
        var values = new List<string>();
        var value = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < row.Length; i++)
        {
            var character = row[i];
            if (character == '"')
            {
                if (quoted && i + 1 < row.Length && row[i + 1] == '"')
                {
                    value.Append('"');
                    i++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (character == ',' && !quoted)
            {
                values.Add(value.ToString());
                value.Clear();
            }
            else
            {
                value.Append(character);
            }
        }

        values.Add(value.ToString());
        return [.. values];
    }
}
