using System;
using System.Globalization;
using Product = Entryleaf.WindowsBrowserSources.Product;

namespace Entryleaf;

// Stable IDs in both the DPAPI vault and portable backup. Shared with the storage checks.
internal static partial class WindowsBrowserSources
{
    internal enum Product { Chrome = 0, Edge = 1 }
}

// Personal credentials never enter the demo catalog, suggestions or WPF data bindings.
internal sealed record BrowserCredential(string Name, string Url, string Username, string Password,
    string Note, Product Source)
{
    public override string ToString() => "[browser credential]";

    internal static string? ValidatedOrigin(BrowserCredential? item)
    {
        static bool Field(string? text) => text is { Length: <= Csv.MaxField } && !text.Contains('\0');
        if (item == null || item.Source is not (Product.Chrome or Product.Edge)
            || !Field(item.Name) || !Field(item.Url) || !Field(item.Username) || !Field(item.Password)
            || !Field(item.Note) || item.Password.Length == 0) return null;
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
            if (Username.Length == 0) return "无用户名";
            // Do not copy arbitrary control characters or split surrogate pairs into labels.
            if (Username.Length < 4 || !char.IsLetterOrDigit(Username[0])) return "••••";
            return Username[0] + "•••" + (char.IsLetterOrDigit(Username[^1]) ? Username[^1].ToString() : "");
        }
    }
}
