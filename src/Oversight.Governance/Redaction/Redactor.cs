using System.Text.RegularExpressions;

namespace Oversight.Governance.Redaction;

/// <summary>
/// Masks personal data before it reaches the audit log, traces or the demo. The rules are deliberately simple
/// and documented: email addresses keep only their domain, eight-digit phone numbers (with or without the +47
/// country code) keep their last two digits, eleven-digit national identity numbers and API tokens are removed.
/// Record identifiers (RPT-, CASE-, PRT-, ORD-, site and asset codes) are never touched because they carry no
/// personal data. An amount written as eight digits with spaces would be masked as a phone number; amounts in
/// this project are written with a thousands separator and a currency, so this does not occur in practice.
/// </summary>
public static partial class Redactor
{
    public const string EmailReplacement = "[email]";

    public const string PhoneReplacement = "[phone]";

    public const string NationalIdReplacement = "[national-id]";

    public const string TokenReplacement = "[token]";

    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        string result = BearerToken().Replace(text, m => m.Groups[1].Value + TokenReplacement);
        result = GitHubToken().Replace(result, TokenReplacement);
        result = NationalId().Replace(result, NationalIdReplacement);
        result = Email().Replace(result, m => EmailReplacement + "@" + m.Groups[1].Value);
        result = Phone().Replace(result, m => PhoneReplacement + m.Groups[2].Value);
        return result;
    }

    /// <summary>True when the text contains something the redactor would change.</summary>
    public static bool ContainsPersonalData(string? text) =>
        !string.IsNullOrEmpty(text) &&
        (Email().IsMatch(text) || Phone().IsMatch(text) || NationalId().IsMatch(text) || BearerToken().IsMatch(text) || GitHubToken().IsMatch(text));

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@([A-Za-z0-9.-]+\.[A-Za-z]{2,})", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    // Exactly eight digits with optional single spaces between them, optionally preceded by +47.
    [GeneratedRegex(@"(?<![\dA-Za-z.,-])(\+47 ?)?\d(?: ?\d){5} ?(\d ?\d)(?![\dA-Za-z.,-])", RegexOptions.CultureInvariant)]
    private static partial Regex Phone();

    [GeneratedRegex(@"(?<![\d-])\d{6} ?\d{5}(?![\d-])", RegexOptions.CultureInvariant)]
    private static partial Regex NationalId();

    [GeneratedRegex(@"(Bearer\s+)[A-Za-z0-9._~+/=-]{8,}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"\b(?:ghp|gho|ghu|ghs|ghr|github_pat)_[A-Za-z0-9_]{16,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex GitHubToken();
}
