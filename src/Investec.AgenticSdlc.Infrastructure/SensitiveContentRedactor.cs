using System.Text.RegularExpressions;

namespace Investec.AgenticSdlc.Infrastructure;

public static partial class SensitiveContentRedactor
{
    [GeneratedRegex(@"(?i)\b(password|passwd|client_secret|clientsecret|api[_-]?key|access[_-]?token|refresh[_-]?token)\s*[:=]\s*[^\s,;<>]+")]
    private static partial Regex SecretAssignment();
    [GeneratedRegex(@"\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b", RegexOptions.IgnoreCase)]
    private static partial Regex Email();
    [GeneratedRegex(@"\b(?:\+?\d[\d ().-]{7,}\d)\b")]
    private static partial Regex Phone();

    public static string Redact(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var redacted = SecretAssignment().Replace(value, "$1=[REDACTED]");
        redacted = Email().Replace(redacted, "[REDACTED_EMAIL]");
        return Phone().Replace(redacted, "[REDACTED_PHONE]");
    }
}
