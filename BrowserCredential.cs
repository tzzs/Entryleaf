using System;
using System.Globalization;

namespace Entryleaf;

// Personal credentials never enter the demo catalog, suggestions or WPF data bindings.
internal sealed record BrowserCredential(string Name, string Url, string Username, string Password,
    string Note, WindowsBrowserSources.Product Source)
{
    public override string ToString() => "[browser credential]";

    internal string Origin
    {
        get
        {
            var uri = new Uri(Url, UriKind.Absolute);
            string host = uri.IdnHost.ToLowerInvariant();
            if (uri.HostNameType == UriHostNameType.IPv6) host = "[" + host + "]";
            return uri.Scheme + "://" + host + (uri.IsDefaultPort ? "" : ":" + uri.Port.ToString(CultureInfo.InvariantCulture));
        }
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
