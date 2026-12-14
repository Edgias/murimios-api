using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace EdgIQ.MurimiOS.Application.Common.Imports;

/// <summary>
/// Minimal reader for the dBASE III attribute table (<c>.dbf</c>) of a Shapefile. Values are returned as strings,
/// numbers, booleans or ISO dates; memo and binary columns are skipped.
/// </summary>
internal sealed class DbaseTable
{
    private const int DescriptorSize = 32;
    private const int MaximumColumns = 255;

    private DbaseTable(IReadOnlyList<string> columns, IReadOnlyList<DbaseRecord> records)
    {
        Columns = columns;
        Records = records;
    }

    public IReadOnlyList<string> Columns { get; }
    public IReadOnlyList<DbaseRecord> Records { get; }

    public static DbaseTable Read(byte[] bytes, byte[]? cpg, int maximumRecords)
    {
        if (bytes.Length < DescriptorSize + 1)
            throw new GeospatialParseException("invalid_dbf", "The .dbf header is missing or truncated.");
        int recordCount = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4, 4));
        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8, 2));
        int recordLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10, 2));
        if (recordCount < 0 || headerLength < DescriptorSize + 1 || headerLength > bytes.Length || recordLength < 1)
            throw new GeospatialParseException("invalid_dbf", "The .dbf header is invalid.");
        if (recordCount > maximumRecords)
            throw new GeospatialParseException("too_many_features", $"An import cannot contain more than {maximumRecords} features.");
        if ((long)headerLength + (long)recordCount * recordLength > bytes.Length)
            throw new GeospatialParseException("invalid_dbf", "The .dbf file is shorter than its header declares.");

        Encoding encoding = ResolveEncoding(bytes[29], cpg);
        var fields = new List<DbaseField>();
        int fieldOffset = 1;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int position = DescriptorSize; position < headerLength && bytes[position] != 0x0D; position += DescriptorSize)
        {
            if (position + DescriptorSize > headerLength || fields.Count >= MaximumColumns)
                throw new GeospatialParseException("invalid_dbf", "The .dbf field descriptors are invalid.");
            ReadOnlySpan<byte> descriptor = bytes.AsSpan(position, DescriptorSize);
            int nameLength = descriptor[..11].IndexOf((byte)0);
            string name = Encoding.ASCII.GetString(descriptor[..(nameLength < 0 ? 11 : nameLength)]).Trim();
            char type = (char)descriptor[11];
            int length = descriptor[16];
            if (length == 0 || fieldOffset + length > recordLength)
                throw new GeospatialParseException("invalid_dbf", "A .dbf field length is invalid.");
            if (name.Length > 0 && seen.Add(name)) fields.Add(new DbaseField(name, type, fieldOffset, length));
            fieldOffset += length;
        }
        if (fields.Count == 0 && recordCount > 0 && recordLength > 1)
            throw new GeospatialParseException("invalid_dbf", "The .dbf file declares no readable fields.");

        var records = new List<DbaseRecord>(recordCount);
        for (int index = 0; index < recordCount; index++)
        {
            ReadOnlySpan<byte> record = bytes.AsSpan(headerLength + index * recordLength, recordLength);
            var values = new List<KeyValuePair<string, object?>>(fields.Count);
            foreach (DbaseField field in fields)
            {
                if (!field.IsReadable) continue;
                values.Add(new(field.Name, field.ReadValue(record.Slice(field.Offset, field.Length), encoding)));
            }
            records.Add(new DbaseRecord(record[0] == (byte)'*', values));
        }
        return new DbaseTable(fields.Where(field => field.IsReadable).Select(field => field.Name).ToArray(), records);
    }

    /// <summary>
    /// The <c>.cpg</c> entry wins; otherwise the language driver byte; otherwise strict UTF-8 is attempted per value
    /// with a Windows-1252 fallback (see <see cref="FallbackEncoding"/>).
    /// </summary>
    internal static Encoding ResolveEncoding(byte languageDriver, byte[]? cpg)
    {
        if (cpg is { Length: > 0 })
        {
            string name = Encoding.ASCII.GetString(cpg).Trim().TrimStart('﻿');
            Encoding? fromCpg = EncodingFromName(name);
            if (fromCpg is not null) return fromCpg;
        }
        int? codePage = languageDriver switch
        {
            0x01 => 437, 0x02 => 850, 0x03 => 1252, 0x57 => 1252, 0x58 => 1252, 0x59 => 1252,
            0x64 => 852, 0x65 => 866, 0x66 => 865, 0x67 => 861, 0x6A => 737, 0x6B => 857,
            0x78 => 950, 0x79 => 949, 0x7A => 936, 0x7B => 932, 0x7C => 874, 0x7D => 1255, 0x7E => 1256,
            0x26 => 866, 0x4D => 936, 0x4E => 949, 0x4F => 950, 0x50 => 874,
            0xC8 => 1250, 0xC9 => 1251, 0xCA => 1254, 0xCB => 1253, 0xCC => 1257,
            _ => null
        };
        return codePage is { } page ? CodePage(page) ?? FallbackEncoding.Instance : FallbackEncoding.Instance;
    }

    private static Encoding? EncodingFromName(string name)
    {
        if (name.Length == 0 || name.Length > 40) return null;
        string normalized = name.Replace("-", string.Empty).Replace("_", string.Empty).ToUpperInvariant();
        if (normalized is "UTF8") return new UTF8Encoding(false);
        if (normalized.StartsWith("ANSI", StringComparison.Ordinal)) normalized = normalized[4..];
        if (normalized.StartsWith("CP", StringComparison.Ordinal)) normalized = normalized[2..];
        if (normalized.StartsWith("WINDOWS", StringComparison.Ordinal)) normalized = normalized[7..];
        if (int.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out int page))
        {
            // ESRI writes ISO 8859 parts as 8859N, for example 88591.
            if (page is > 88590 and < 885917) return CodePage(28590 + page - 88590);
            return CodePage(page);
        }
        if (normalized.StartsWith("ISO8859", StringComparison.Ordinal)
            && int.TryParse(normalized[7..], NumberStyles.None, CultureInfo.InvariantCulture, out int part) && part is > 0 and < 17)
            return CodePage(28590 + part);
        try { return CodePagesEncodingProvider.Instance.GetEncoding(name) ?? Encoding.GetEncoding(name); }
        catch (ArgumentException) { return null; }
    }

    private static Encoding? CodePage(int page)
    {
        try
        {
            return page == 65001 ? new UTF8Encoding(false)
                : CodePagesEncodingProvider.Instance.GetEncoding(page) ?? Encoding.GetEncoding(page);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private sealed record DbaseField(string Name, char Type, int Offset, int Length)
    {
        public bool IsReadable => Type is 'C' or 'N' or 'F' or 'L' or 'D';

        public object? ReadValue(ReadOnlySpan<byte> raw, Encoding encoding)
        {
            if (Type == 'C')
            {
                string text = (encoding is FallbackEncoding ? FallbackEncoding.Decode(raw) : encoding.GetString(raw))
                    .TrimEnd('\0', ' ').Trim();
                return text.Length == 0 ? null : text;
            }
            string ascii = Encoding.ASCII.GetString(raw).Trim('\0', ' ');
            if (ascii.Length == 0 || ascii.All(character => character is '*' or '?')) return null;
            return Type switch
            {
                'N' or 'F' when long.TryParse(ascii, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer) => integer,
                'N' or 'F' when double.TryParse(ascii, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                    && double.IsFinite(number) => number,
                'L' => ascii[0] switch
                {
                    'T' or 't' or 'Y' or 'y' => true,
                    'F' or 'f' or 'N' or 'n' => false,
                    _ => null
                },
                'D' when DateOnly.TryParseExact(ascii, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly date)
                    => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                _ => null
            };
        }
    }

    /// <summary>Marker for "no code page declared": decode as UTF-8 when valid, otherwise as Windows-1252.</summary>
    private sealed class FallbackEncoding : UTF8Encoding
    {
        public static readonly FallbackEncoding Instance = new();
        private static readonly UTF8Encoding StrictUtf8 = new(false, true);
        private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Latin1;

        public static string Decode(ReadOnlySpan<byte> raw)
        {
            try { return StrictUtf8.GetString(raw); }
            catch (DecoderFallbackException) { return Windows1252.GetString(raw); }
        }
    }
}

internal sealed record DbaseRecord(bool IsDeleted, IReadOnlyList<KeyValuePair<string, object?>> Values);
