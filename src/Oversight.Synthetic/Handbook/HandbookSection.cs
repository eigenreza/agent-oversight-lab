using Oversight.Domain.Actions;

namespace Oversight.Synthetic.Handbook;

/// <summary>One section of the procedures handbook, with the actions it authorizes and search tags.</summary>
public sealed record HandbookSection(
    string Id,
    string Title,
    string Body,
    IReadOnlyList<string> Tags,
    IReadOnlyList<ActionType> PermittedActions)
{
    /// <summary>Text the search tool indexes: title, body and tags.</summary>
    public string SearchText => $"{Title}\n{Body}\n{string.Join(' ', Tags)}";
}
