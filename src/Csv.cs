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
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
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
        var bytes = GC.AllocateArray<byte>((int)length, pinned: true);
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
        // Only the demo format uses immutable strings. Personal imports use Cells.
        foreach (var (number, row) in Cells(bytes))
            yield return (number, row.ConvertAll(static cell => cell.ToString()));
    }

    // A row borrows its fields from the iterator. Copy any retained fields before disposal.
    internal static IEnumerable<(int Number, List<ReadOnlyMemory<char>> Fields)> Cells(byte[] bytes)
    {
        if (bytes.Length > MaxBytes) throw new InvalidDataException("INPUT_SIZE");
        int length;
        try { length = Utf8.GetCharCount(bytes); }
        catch (DecoderFallbackException) { throw new InvalidDataException("INPUT_ENCODING"); }
        // Keep the full export out of immutable strings, including on early iterator disposal.
        var csv = GC.AllocateArray<char>(length, pinned: true);
        try
        {
            Utf8.GetChars(bytes, csv);
            if (csv.AsSpan().Contains('\0')) throw new InvalidDataException("NUL_CHARACTER");
            foreach (var row in Parse(csv)) yield return row;
        }
        finally { Array.Clear(csv); }
    }

    static IEnumerable<(int Number, List<ReadOnlyMemory<char>> Fields)> Parse(char[] csv)
    {
        int rows = 0, width = 0;
        int pos = csv.Length > 0 && csv[0] == '\uFEFF' ? 1 : 0;
        ReadOnlyMemory<char> ReadField()
        {
            if (pos == csv.Length || csv[pos] != '"')
            {
                int start = pos;
                int length = csv.AsSpan(start).IndexOfAny(Delimiters);
                pos = length < 0 ? csv.Length : start + length;
                if (pos - start > MaxField) throw new InvalidDataException("FIELD_SIZE");
                if (pos < csv.Length && csv[pos] == '"') throw new InvalidDataException("CSV_SYNTAX");
                return csv.AsMemory(start, pos - start);
            }

            // Unescape doubled quotes in the consumed part of the same wipeable buffer.
            int first = ++pos, written = 0;
            while (true)
            {
                int end = Array.IndexOf(csv, '"', pos);
                int length = (end < 0 ? csv.Length : end) - pos;
                if (written + length > MaxField) throw new InvalidDataException("FIELD_SIZE");
                if (end < 0) throw new InvalidDataException("CSV_SYNTAX");
                if (first + written != pos) Array.Copy(csv, pos, csv, first + written, length);
                written += length;
                pos = end + 1;
                if (pos == csv.Length || csv[pos] != '"')
                    return csv.AsMemory(first, written);
                if (written == MaxField) throw new InvalidDataException("FIELD_SIZE");
                csv[first + written++] = '"';
                pos++;
            }
        }

        while (pos < csv.Length)
        {
            var row = new List<ReadOnlyMemory<char>>(5);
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
