using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ScreenHelper.Providers;

internal sealed class CliProxy(IReadOnlyDictionary<string, string?>? overrides, bool omp = false)
{
    private const string ProviderPrefix = "PI_PROXY_";
    private const string Hidden = "[скрыто]";
    private static readonly Regex UrlCredentials = new(
        @"([A-Za-z][A-Za-z0-9+.-]*://)[^/\s?#""\\]+@", RegexOptions.NonBacktracking);
    private static readonly Regex JsonString = new(
        @"""(?:[^""\\\x00-\x1f]|\\(?:[""\\/bfnrt]|u[0-9a-fA-F]{4}))*""", RegexOptions.NonBacktracking);

    public ProcessStartInfo CreateStartInfo(string executable, string workingDirectory)
    {
        var info = CliProcess.CreateStartInfo(executable, workingDirectory);
        if (overrides != null)
        {
            foreach (var (name, value) in overrides)
            {
                if (value == null || !IsProxyVariable(name))
                    continue;
                if (value.Contains('\0'))
                    throw new InvalidOperationException($"Значение {name} в настройках прокси содержит недопустимый нулевой символ.");
                info.Environment[name] = value;
            }
        }
        return info;
    }

    public string Redact(string diagnostic, ProcessStartInfo info)
    {
        if (diagnostic.Length == 0)
            return diagnostic;

        HashSet<string>? credentials = null;
        // Read the child environment, not just the overrides: inherited credentials
        // can also appear by themselves in CLI diagnostics.
        foreach (var (key, value) in info.Environment)
        {
            if (string.IsNullOrEmpty(value) || !key.Contains("PROXY", StringComparison.OrdinalIgnoreCase))
                continue;
            string name = key.ToUpperInvariant();
            if (name != "NO_PROXY" && IsProxyVariable(name))
                AddCredentials(value, ref credentials);
        }

        Regex? tokens = null;
        string RedactPlain(string text)
        {
            text = UrlCredentials.Replace(text, "$1" + Hidden + "@");
            if (credentials == null || !credentials.Any(value => text.Contains(value, StringComparison.Ordinal)))
                return text;

            // Replace complete tokens rather than fragments inside unrelated words.
            tokens ??= new Regex($@"(?<!\w)(?:{string.Join("|", credentials
                .OrderByDescending(value => value.Length).Select(Regex.Escape))})(?!\w)");
            return tokens.Replace(text, Hidden);
        }

        // CLI diagnostics may contain JSON strings, even within otherwise plain text.
        // Redact the decoded text so different escaped spellings are covered.
        if (diagnostic.Contains('\\') && diagnostic.Contains('"'))
            diagnostic = JsonString.Replace(diagnostic, match =>
            {
                if (!match.ValueSpan.Contains('\\'))
                    return match.Value;
                string decoded;
                try
                {
                    decoded = JsonSerializer.Deserialize<string>(match.Value)!;
                }
                catch (JsonException)
                {
                    return match.Value;
                }
                var safe = RedactPlain(decoded);
                return safe == decoded ? match.Value
                    : $"\"{JsonEncodedText.Encode(safe, JavaScriptEncoder.UnsafeRelaxedJsonEscaping)}\"";
            });
        return RedactPlain(diagnostic);
    }

    private static void AddCredentials(string value, ref HashSet<string>? credentials)
    {
        // Read the original authority: Uri.UserInfo can normalize away escapes
        // that the CLI still uses in a diagnostic. Proxies may omit the scheme.
        var authority = value.AsSpan().Trim();
        int scheme = authority.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
            authority = authority[(scheme + 3)..];
        int end = authority.IndexOfAny('/', '?', '#');
        if (end >= 0)
            authority = authority[..end];
        int at = authority.LastIndexOf('@');
        if (at <= 0)
            return;

        var userInfo = authority[..at];
        int colon = userInfo.IndexOf(':');
        credentials ??= new(StringComparer.Ordinal);
        if (colon < 0)
        {
            AddCredential(userInfo, credentials);
            return;
        }
        AddCredential(userInfo[..colon], credentials);
        AddCredential(userInfo[(colon + 1)..], credentials);
    }

    private static void AddCredential(ReadOnlySpan<char> value, HashSet<string> credentials)
    {
        if (value.IsEmpty)
            return;
        string original = value.ToString();
        credentials.Add(original);
        credentials.Add(Uri.UnescapeDataString(original));
    }

    private bool IsProxyVariable(string name)
    {
        if (name is "HTTP_PROXY" or "HTTPS_PROXY" or "ALL_PROXY" or "NO_PROXY")
            return true;
        if (!omp)
            return false;
        if (name == "PI_PROXY")
            return true;
        if (!name.StartsWith(ProviderPrefix, StringComparison.Ordinal) || name.Length == ProviderPrefix.Length)
            return false;
        foreach (char ch in name.AsSpan(ProviderPrefix.Length))
            if (ch is not (>= 'A' and <= 'Z' or >= '0' and <= '9' or '_'))
                return false;
        return true;
    }
}
