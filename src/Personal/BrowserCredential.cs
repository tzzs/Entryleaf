using System;
using System.Collections.Generic;
using System.Globalization;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

// Stable IDs in both the DPAPI vault and portable backup. Shared with the storage checks.
internal static partial class WindowsBrowserSources
{
    internal enum Product { Chrome = 0, Edge = 1 }
}

// Personal credentials never enter the demo catalog, suggestions or WPF data bindings.
internal sealed record BrowserCredential(string Name, string Url, SecretField Username, SecretField Password,
    SecretField Note, Product Source)
{
    public override string ToString() => "[browser credential]";

    internal static string? ValidatedOrigin(BrowserCredential? item)
    {
        static bool Field(string? text) => text is { Length: <= Csv.MaxField } && !text.Contains('\0');
        if (item == null || item.Source is not (Product.Chrome or Product.Edge)
            || !Field(item.Name) || !Field(item.Url) || !item.Username.Valid || !item.Password.Valid
            || !item.Note.Valid || item.Password.Length == 0) return null;
        foreach (char c in item.Url)
            if (char.IsControl(c) || char.IsWhiteSpace(c)) return null;

        try
        {
            if (!Uri.TryCreate(item.Url, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https") || !uri.IsWellFormedOriginalString()
                || uri.IdnHost.Length == 0
                // KeepDelimiter rejects even empty user information in https://@host/.
                || uri.GetComponents(UriComponents.UserInfo | UriComponents.KeepDelimiter, UriFormat.UriEscaped) != "")
                return null;
            return FormatOrigin(uri);
        }
        catch (UriFormatException) { return null; }
    }

    internal string Origin => FormatOrigin(new Uri(Url, UriKind.Absolute));

    static string FormatOrigin(Uri uri)
    {
        string host = uri.IdnHost.ToLowerInvariant();
        if (uri.HostNameType == UriHostNameType.IPv6) host = "[" + host + "]";
        return uri.Scheme + "://" + host + (uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(CultureInfo.InvariantCulture));
    }

    internal string Masked
    {
        get
        {
            var user = Username.Span;
            if (user.IsEmpty) return "无用户名";
            // Do not copy arbitrary control characters or split surrogate pairs into labels.
            if (user.Length < 4 || !char.IsLetterOrDigit(user[0])) return "••••";
            return user[0] + "•••" + (char.IsLetterOrDigit(user[^1]) ? user[^1].ToString() : "");
        }
    }
}

// A slice of an operation's clearable storage. Equality is ordinal and based on
// content, including when comparing rows parsed from different exports.
internal readonly struct SecretField(ReadOnlyMemory<char> value) : IEquatable<SecretField>
{
    internal ReadOnlySpan<char> Span => value.Span;
    internal int Length => value.Length;
    internal bool Valid => !value.Equals(default(ReadOnlyMemory<char>)) && value.Length <= Csv.MaxField && !Span.Contains('\0');
    public bool Equals(SecretField other) => Span.SequenceEqual(other.Span);
    public override bool Equals(object? other) => other is SecretField field && Equals(field);
    public override int GetHashCode() => string.GetHashCode(Span, StringComparison.Ordinal);
    public static bool operator ==(SecretField a, SecretField b) => a.Equals(b);
    public static bool operator !=(SecretField a, SecretField b) => !a.Equals(b);
    public override string ToString() => "[redacted]";

    // Allows synthetic fixtures to supply existing literals. Never convert back implicitly.
    public static implicit operator SecretField(string? literal) => new(literal.AsMemory());
}

// The importer, disk reader and backup reader share this lifetime rule. Clear all
// fields together, including skipped, duplicate and partially parsed records.
internal sealed class CredentialBuffers : IDisposable
{
    readonly List<char[]> blocks = [];
    Memory<char> remaining;
    bool disposed;

    internal Memory<char> Reserve(int count)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if ((uint)count > Csv.MaxField) throw new System.IO.InvalidDataException("FIELD_SIZE");
        if (count == 0) return Array.Empty<char>();
        if (remaining.Length < count)
        {
            var block = GC.AllocateArray<char>(Math.Max(count, 4096), pinned: true);
            blocks.Add(block);
            remaining = block;
        }
        var result = remaining[..count];
        remaining = remaining[count..];
        return result;
    }

    internal SecretField Copy(ReadOnlySpan<char> text)
    {
        var target = Reserve(text.Length);
        text.CopyTo(target.Span);
        return new SecretField(target);
    }

    public void Dispose()
    {
        disposed = true;
        foreach (var block in blocks) Array.Clear(block);
        blocks.Clear();
        remaining = default;
    }
}
