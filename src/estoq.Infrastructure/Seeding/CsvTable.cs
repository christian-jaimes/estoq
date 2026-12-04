using System.Text;

namespace Estoq.Infrastructure.Seeding;

/// <summary>A development CSV file (RFC 4180 quoting). Columns are read by header name or by position.</summary>
public sealed class CsvTable
{
    private readonly Dictionary<string, int> _columns;

    private CsvTable(List<string[]> rows, Dictionary<string, int> columns)
    {
        Rows = rows;
        _columns = columns;
    }

    public IReadOnlyList<string[]> Rows { get; }

    public static CsvTable Load(string path)
    {
        var rows = Parse(File.ReadAllText(path, Encoding.UTF8));
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (rows.Count > 0)
        {
            for (var i = 0; i < rows[0].Length; i++)
            {
                var name = rows[0][i].Trim();
                if (name.Length > 0)
                {
                    columns.TryAdd(name, i);
                }
            }

            rows.RemoveAt(0);
        }

        return new CsvTable(rows, columns);
    }

    public string Get(string[] row, string column)
    {
        ArgumentNullException.ThrowIfNull(row);
        return _columns.TryGetValue(column, out var index) && index < row.Length ? row[index].Trim() : "";
    }

    private static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    quoted = true;
                    break;
                case ',':
                    fields.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    fields.Add(field.ToString());
                    field.Clear();
                    AddRow(rows, fields);
                    fields = [];
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        if (field.Length > 0 || fields.Count > 0)
        {
            fields.Add(field.ToString());
            AddRow(rows, fields);
        }

        return rows;
    }

    private static void AddRow(List<string[]> rows, List<string> fields)
    {
        if (fields.Count > 1 || fields[0].Length > 0)
        {
            rows.Add([.. fields]);
        }
    }
}
