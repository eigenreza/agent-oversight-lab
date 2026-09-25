using System.Text;

namespace Oversight.Web.Services;

/// <summary>Small text helpers shared by the demo pages.</summary>
public static class Wording
{
    /// <summary>Turns an identifier such as AmbiguousAsset or hidden_instructions into "ambiguous asset".</summary>
    public static string Pretty(string identifier)
    {
        ArgumentNullException.ThrowIfNull(identifier);
        var sb = new StringBuilder(identifier.Length + 4);
        foreach (char c in identifier)
        {
            if (char.IsUpper(c) && sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append(c == '_' ? ' ' : char.ToLowerInvariant(c));
        }

        return sb.ToString();
    }
}
