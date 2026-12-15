using System.Text;

namespace EdgIQ.MurimiOS.Application.Common.Traceability.Fsma204;

/// <summary>Writes FSMA 204 records as the electronic sortable spreadsheet (CSV, RFC 4180, UTF-8).</summary>
public static class Fsma204SortableSpreadsheet
{
    public const string Version = "fsma204-sortable-1.0.0";

    /// <summary>Rows in a stable, sortable order: event date, lot code, then event type.</summary>
    public static IReadOnlyList<Fsma204Record> Order(IEnumerable<Fsma204Record> records) => records
        .OrderBy(x => x.EventDate).ThenBy(x => x[Fsma204Columns.TraceabilityLotCode] ?? x.LotReference, StringComparer.Ordinal)
        .ThenBy(x => x.Event).ThenBy(x => x[Fsma204Columns.InputTraceabilityLotCode], StringComparer.Ordinal).ToArray();

    public static string Write(IEnumerable<Fsma204Record> records)
    {
        var output = new StringBuilder();
        output.AppendJoin(',', Fsma204Columns.All.Select(Escape)).Append("\r\n");
        foreach (Fsma204Record record in Order(records))
            output.AppendJoin(',', Fsma204Columns.All.Select(column => Escape(record[column]))).Append("\r\n");
        return output.ToString();
    }

    private static string Escape(string? value)
    {
        string result = value ?? string.Empty;
        // Neutralise spreadsheet formulas in user-entered text; signed coordinates and numbers stay as they are.
        if (result.Length > 0 && (result[0] is '=' or '+' or '@' or '\t' or '\r'
            || (result[0] == '-' && (result.Length == 1 || !char.IsAsciiDigit(result[1])))))
            result = "'" + result;
        return result.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? $"\"{result.Replace("\"", "\"\"")}\"" : result;
    }
}
