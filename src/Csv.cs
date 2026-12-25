using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Entryleaf;

internal static class Csv
{
    internal const int MaxBytes = 2 * 1024 * 1024;
    internal const int MaxRows = 10_000;
    internal const int MaxField = 16_384;
    static readonly UTF8Encoding Utf8 = new(false, true);
    static readonly SearchValues<char> Delimiters = SearchValues.Create(",\"\r\n");

    // A file from the foreground picker remains entirely under the user's control.
    internal static byte[] ReadSelected(string path)
    {
        ValidateSelectedPath(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(stream);
    }

    internal static void ValidateSelectedPath(string path)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || path.Length < 7 ||
            !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] != '\\' || path.AsSpan(3).Contains(':') ||
            Path.GetFullPath(path) != path) throw new InvalidDataException("LOCAL_CSV_ONLY");
        LocalPath.Check(path);
    }

    internal static byte[] Read(FileStream stream)
    {
        long length = stream.Length;
        if (length > MaxBytes) throw new InvalidDataException("INPUT_SIZE");
        var bytes = new byte[length];
        try
        {
            stream.ReadExactly(bytes);
            if (stream.ReadByte() != -1) throw new InvalidDataException("INPUT_SIZE");
            return bytes;
        }
        catch { CryptographicOperations.ZeroMemory(bytes); throw; }
    }

    // Row zero is the header. Each importer checks its own schema and account rules.
    internal static IEnumerable<(int Number, List<string> Fields)> Rows(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidDataException("INPUT_SIZE");
        string csv;
        try { csv = Utf8.GetString(bytes); }
        catch (DecoderFallbackException) { throw new InvalidDataException("INPUT_ENCODING"); }
        if (csv.Contains('\0')) throw new InvalidDataException("NUL_CHARACTER");

        int rows = 0, width = 0;
        int pos = csv.StartsWith('\uFEFF') ? 1 : 0;
        string ReadField()
        {
            if (pos == csv.Length || csv[pos] != '"')
            {
                int start = pos;
                int length = csv.AsSpan(start).IndexOfAny(Delimiters);
                pos = length < 0 ? csv.Length : start + length;
                if (pos - start > MaxField) throw new InvalidDataException("FIELD_SIZE");
                if (pos < csv.Length && csv[pos] == '"') throw new InvalidDataException("CSV_SYNTAX");
                return csv[start..pos];
            }

            // Only doubled quotes require assembling multiple slices.
            pos++;
            StringBuilder? field = null;
            while (true)
            {
                int end = csv.IndexOf('"', pos);
                int length = (end < 0 ? csv.Length : end) - pos;
                if ((field?.Length ?? 0) + length > MaxField) throw new InvalidDataException("FIELD_SIZE");
                if (end < 0) throw new InvalidDataException("CSV_SYNTAX");
                int start = pos;
                pos = end + 1;
                if (pos == csv.Length || csv[pos] != '"')
                    return field == null ? csv[start..end] : field.Append(csv, start, length).ToString();
                field ??= new StringBuilder();
                if (field.Length + length == MaxField) throw new InvalidDataException("FIELD_SIZE");
                field.Append(csv, start, length + 1);
                pos++;
            }
        }

        while (pos < csv.Length)
        {
            var row = new List<string>(5);
            while (true)
            {
                if (row.Count == 5) throw new InvalidDataException("COLUMN_COUNT");
                row.Add(ReadField());
                if (pos == csv.Length) break;
                char delimiter = csv[pos++];
                if (delimiter == ',') continue;
                if (delimiter == '\n') break;
                if (delimiter != '\r' || pos == csv.Length || csv[pos++] != '\n')
                    throw new InvalidDataException("CSV_SYNTAX");
                break;
            }

            if (width == 0) width = row.Count;
            else
            {
                if (row.Count != width) throw new InvalidDataException("COLUMN_COUNT");
                if (++rows > MaxRows) throw new InvalidDataException("ROW_LIMIT");
            }
            yield return (rows, row);
        }
        if (width == 0) throw new InvalidDataException("HEADER");
    }
}
