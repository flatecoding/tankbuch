using System.Text;

namespace Tankbuch.Import;

/// <summary>
/// Minimaler CSV-Leser: Trennzeichen wird aus der Kopfzeile erkannt (";" wie bei LibreOffice/Excel
/// auf Deutsch, sonst Tab oder ","), Felder dürfen in Anführungszeichen stehen ("" = ").
/// </summary>
public sealed class CsvTable
{
    private CsvTable(char separator, IReadOnlyList<string> header, IReadOnlyList<CsvLine> lines)
    {
        Separator = separator;
        Header = header;
        Lines = lines;
    }

    public char Separator { get; }

    public IReadOnlyList<string> Header { get; }

    public IReadOnlyList<CsvLine> Lines { get; }

    public static CsvTable Parse(string text)
    {
        // BOM und unterschiedliche Zeilenenden tolerieren
        var rawLines = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        var headerIndex = Array.FindIndex(rawLines, l => !string.IsNullOrWhiteSpace(l));
        if (headerIndex < 0)
        {
            throw new FormatException("Die CSV-Datei ist leer.");
        }

        var separator = DetectSeparator(rawLines[headerIndex]);
        var header = SplitLine(rawLines[headerIndex], separator).Select(h => h.Trim()).ToList();

        var lines = new List<CsvLine>();
        for (var i = headerIndex + 1; i < rawLines.Length; i++)
        {
            var raw = rawLines[i];
            if (string.IsNullOrWhiteSpace(raw) || raw.TrimStart().StartsWith('#'))
            {
                continue; // Leerzeilen und Kommentare (#) überspringen
            }

            var fields = SplitLine(raw, separator);
            if (fields.All(string.IsNullOrWhiteSpace))
            {
                continue; // z. B. ";;;;;" aus der Tabellenkalkulation
            }

            lines.Add(new CsvLine(i + 1, fields));
        }

        return new CsvTable(separator, header, lines);
    }

    private static char DetectSeparator(string headerLine)
    {
        if (headerLine.Contains(';'))
        {
            return ';';
        }

        return headerLine.Contains('\t') ? '\t' : ',';
    }

    internal static List<string> SplitLine(string line, char separator)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"' && current.ToString().Trim().Length == 0)
            {
                quoted = true;
                current.Clear();
            }
            else if (c == separator)
            {
                fields.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }

        fields.Add(current.ToString());
        return fields;
    }
}

/// <param name="LineNumber">Zeilennummer in der Datei (ab 1), für Meldungen.</param>
/// <param name="Fields">Rohwerte der Spalten.</param>
public sealed record CsvLine(int LineNumber, IReadOnlyList<string> Fields)
{
    public string Get(int? column) =>
        column is { } c && c < Fields.Count ? Fields[c].Trim() : string.Empty;
}
