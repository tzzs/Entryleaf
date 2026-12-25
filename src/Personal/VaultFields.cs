using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

// Both formats use the same five length-prefixed UTF-8 fields. Only the disk
// format appends a source ID. In memory the source is part of the masked listing.
internal static class VaultFields
{
    static readonly UTF8Encoding Utf8 = new(false, true);

    internal static int Size(BrowserCredential item) =>
        5 * sizeof(int) + Utf8.GetByteCount(item.Name) + Utf8.GetByteCount(item.Url) +
        Utf8.GetByteCount(item.Username) + Utf8.GetByteCount(item.Password) + Utf8.GetByteCount(item.Note);

    internal ref struct Writer(Span<byte> buffer)
    {
        Span<byte> remaining = buffer;

        internal void Number(int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(remaining, value);
            remaining = remaining[sizeof(int)..];
        }

        void Text(string value)
        {
            int length = Utf8.GetBytes(value, remaining[sizeof(int)..]);
            Number(length);
            remaining = remaining[length..];
        }

        internal void Write(BrowserCredential item)
        {
            Text(item.Name);
            Text(item.Url);
            Text(item.Username);
            Text(item.Password);
            Text(item.Note);
        }
    }

    internal ref struct Reader(ReadOnlySpan<byte> buffer)
    {
        ReadOnlySpan<byte> remaining = buffer;
        internal bool AtEnd => remaining.IsEmpty;

        internal int Number()
        {
            int value = BinaryPrimitives.ReadInt32LittleEndian(remaining);
            remaining = remaining[sizeof(int)..];
            return value;
        }

        ReadOnlySpan<byte> Field()
        {
            int length = Number();
            if (length < 0 || length > 3 * Csv.MaxField || length > remaining.Length)
                throw new InvalidDataException();
            var field = remaining[..length];
            remaining = remaining[length..];
            return field;
        }

        string Text() => Utf8.GetString(Field());

        internal BrowserCredential Read(Product? source = null) =>
            new(Text(), Text(), Text(), Text(), Text(), source ?? (Product)Number());

        internal RevealedSecret Reveal()
        {
            Field(); // name
            Field(); // URL
            return new(Text(), Text(), Text());
        }

        internal bool Matches(string term, Span<char> scratch)
        {
            if (Contains(Field(), term, scratch)) return true;
            Field(); // Skip the URL path. The origin has already been checked.
            return Contains(Field(), term, scratch);
        }

        static bool Contains(ReadOnlySpan<byte> bytes, string term, Span<char> scratch)
        {
            int length = Utf8.GetChars(bytes, scratch);
            return scratch[..length].Contains(term, StringComparison.OrdinalIgnoreCase);
        }
    }
}
