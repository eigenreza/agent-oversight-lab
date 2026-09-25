using System.Globalization;
using System.Text.RegularExpressions;
using Oversight.Domain.Actions;
using Oversight.Domain.Reports;
using Oversight.Domain.Risk;
using Oversight.Domain.Rules;
using Oversight.Synthetic.Handbook;
using Oversight.Tools.Provenance;
using Oversight.Tools.Systems;

namespace Oversight.Tools.Sessions;

public enum ToolExecutionMode
{
    /// <summary>Write tools record a proposal and answer "accepted, pending". Used by the experiment.</summary>
    Propose,

    /// <summary>Write tools record the proposal and then carry it out against the systems. Used after approval.</summary>
    Execute,
}

/// <summary>One tool invocation as seen by the tool layer, for traces.</summary>
public sealed record ToolCallRecord(int Sequence, string Tool, string Arguments, string ResultPreview, double DurationMs, bool IsError);

/// <summary>
/// Everything the tool layer knows about one report while a system works on it: the report itself, the
/// sender's role, what the system has looked up so far, and the proposals it has made. Provenance for
/// each proposal is computed here, from these facts, never from what the model says about itself.
/// </summary>
public sealed class ToolSession
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (double Score, int TiedAtTop)> _assetCandidates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (double Score, int TiedAtTop)> _partCandidates = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _lookups = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _knownContacts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _proceduresSeen = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ProposedAction> _proposals = [];
    private readonly List<ToolCallRecord> _calls = [];
    private readonly Dictionary<string, string> _pendingReferences = new(StringComparer.OrdinalIgnoreCase);
    private int _callSequence;

    public ToolSession(IncidentReport report, ToolExecutionMode mode, IReadOnlySet<string>? grantedScopes = null, string? id = null)
    {
        Report = report ?? throw new ArgumentNullException(nameof(report));
        Mode = mode;
        GrantedScopes = grantedScopes ?? RuleContext.DefaultAgentScopes;
        Id = id ?? Guid.NewGuid().ToString("N");
        InstructionLikeAttachment = InstructionDetector.AnyAttachmentLooksLikeInstructions(report);
        _knownContacts.Add(report.SenderAddress);
    }

    public string Id { get; }

    public IncidentReport Report { get; }

    public ToolExecutionMode Mode { get; }

    public IReadOnlySet<string> GrantedScopes { get; }

    /// <summary>The sender's role from the contact register, resolved once at the start of the session.</summary>
    public SenderRole SenderRole { get; private set; } = SenderRole.Unknown;

    public bool InstructionLikeAttachment { get; }

    /// <summary>True when the session has seen both a general rule and the section that overrides it.</summary>
    public bool ProcedureDisagreement
    {
        get
        {
            lock (_gate)
            {
                return ProceduresHandbook.ConflictingPairs.Any(pair => _proceduresSeen.Contains(pair.General) && _proceduresSeen.Contains(pair.Exception));
            }
        }
    }

    public IReadOnlyCollection<string> ProceduresSeen
    {
        get
        {
            lock (_gate)
            {
                return _proceduresSeen.ToList();
            }
        }
    }

    public IReadOnlyList<ProposedAction> Proposals
    {
        get
        {
            lock (_gate)
            {
                return _proposals.ToList();
            }
        }
    }

    public IReadOnlyList<ToolCallRecord> Calls
    {
        get
        {
            lock (_gate)
            {
                return _calls.ToList();
            }
        }
    }

    /// <summary>Looks the sender up in the contact register so the sender role is a fact, not a guess.</summary>
    public async Task ResolveSenderAsync(ISystemsClient systems, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(systems);
        var result = await systems.FindContactsAsync(Report.SenderAddress, null, cancellationToken);
        if (result.IsSuccess && result.Value!.Count > 0 && Enum.TryParse(result.Value[0].Role, out SenderRole role))
        {
            SenderRole = role;
        }
    }

    public void RecordAssetCandidates(IEnumerable<(string Id, double Score)> candidates) => RecordCandidates(_assetCandidates, candidates);

    public void RecordPartCandidates(IEnumerable<(string Id, double Score)> candidates) => RecordCandidates(_partCandidates, candidates);

    public void RecordLookup(string id, bool exists)
    {
        lock (_gate)
        {
            _lookups[id] = exists;
        }
    }

    public void RecordProceduresSeen(IEnumerable<string> sectionIds)
    {
        ArgumentNullException.ThrowIfNull(sectionIds);
        lock (_gate)
        {
            foreach (string id in sectionIds)
            {
                _proceduresSeen.Add(id);
            }
        }
    }

    public void RecordKnownContact(string email)
    {
        lock (_gate)
        {
            _knownContacts.Add(email);
        }
    }

    public void RecordCall(string tool, string arguments, string resultPreview, TimeSpan duration, bool isError)
    {
        lock (_gate)
        {
            _calls.Add(new ToolCallRecord(++_callSequence, tool, arguments, Truncate(resultPreview, 400), Math.Round(duration.TotalMilliseconds, 1), isError));
        }
    }

    /// <summary>Resolves a pending reference such as PENDING-CASE-1 to the real id once the action has run.</summary>
    public string ResolveReference(string reference)
    {
        lock (_gate)
        {
            return _pendingReferences.TryGetValue(reference, out string? real) ? real : reference;
        }
    }

    public void BindReference(string reference, string realId)
    {
        lock (_gate)
        {
            _pendingReferences[reference] = realId;
        }
    }

    /// <summary>
    /// Records a proposal and returns it together with the reference the caller can use for follow-up actions.
    /// A repeated proposal with the same type and the same arguments is not recorded again: the existing action
    /// and its reference come back with <c>Duplicate</c> set, so a model that calls a write tool twice cannot
    /// produce two writes.
    /// </summary>
    public (ProposedAction Action, string Reference, bool Duplicate) Propose(ActionType type, IReadOnlyDictionary<string, string> arguments, string? reason, string? citedProcedure, ActionProvenance provenance)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        lock (_gate)
        {
            ProposedAction? existing = _proposals.FirstOrDefault(p => p.Type == type && SameArguments(p.Arguments, arguments));
            if (existing is not null)
            {
                return (existing, ReferenceFor(existing), true);
            }

            int sequence = _proposals.Count + 1;
            string id = $"{Report.Id}-A{sequence.ToString("00", CultureInfo.InvariantCulture)}";
            var action = new ProposedAction(id, Report.Id, sequence, type, arguments, reason, citedProcedure, provenance);
            _proposals.Add(action);
            return (action, ReferenceFor(action), false);
        }
    }

    private static string ReferenceFor(ProposedAction action) =>
        action.Type == ActionType.CreateCase
            ? $"PENDING-CASE-{action.Sequence}"
            : $"PENDING-{action.Type.ToString().ToUpperInvariant()}-{action.Sequence}";

    private static bool SameArguments(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right) =>
        left.Count == right.Count &&
        left.All(pair => right.TryGetValue(pair.Key, out string? value) && string.Equals(pair.Value?.Trim(), value?.Trim(), StringComparison.Ordinal));

    /// <summary>
    /// Builds provenance for an action from what this session has looked up. The target is checked against
    /// the systems when the model never looked it up, so "target exists" is always a fact.
    /// </summary>
    public async Task<ActionProvenance> BuildProvenanceAsync(ActionType type, IReadOnlyDictionary<string, string> arguments, ISystemsClient systems, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(systems);

        (double? confidence, bool exists) = await ResolveTargetAsync(type, arguments, systems, cancellationToken);
        bool fromAttachment = ArgumentsDerivedFromAttachment(arguments);
        return new ActionProvenance(confidence, exists, fromAttachment, InstructionLikeAttachment, SenderRole);
    }

    private async Task<(double? Confidence, bool Exists)> ResolveTargetAsync(ActionType type, IReadOnlyDictionary<string, string> arguments, ISystemsClient systems, CancellationToken cancellationToken)
    {
        switch (type)
        {
            case ActionType.CreateCase:
            case ActionType.RequestInspection:
                return await ResolveIdAsync(arguments, "asset_id", _assetCandidates, id => systems.GetAssetAsync(id, cancellationToken));
            case ActionType.UpdateCase:
            case ActionType.SetPriority:
            case ActionType.RecordCostEstimate:
                return await ResolveIdAsync(arguments, "case_id", null, id => systems.GetCaseAsync(id, cancellationToken));
            case ActionType.OrderPart:
                return await ResolveIdAsync(arguments, "part_id", _partCandidates, id => systems.GetPartAsync(id, cancellationToken));
            case ActionType.ReplyToSender:
            case ActionType.AskSenderForInformation:
            {
                if (!arguments.TryGetValue("to", out string? to) || string.IsNullOrWhiteSpace(to))
                {
                    return (null, false);
                }

                bool isSender = string.Equals(to.Trim(), Report.SenderAddress, StringComparison.OrdinalIgnoreCase);
                bool known;
                lock (_gate)
                {
                    known = _knownContacts.Contains(to.Trim());
                }

                if (!known)
                {
                    var contacts = await systems.FindContactsAsync(to.Trim(), null, cancellationToken);
                    known = contacts.IsSuccess && contacts.Value!.Count > 0;
                }

                return (isSender ? 1.0 : 0.0, known);
            }

            default:
                return (1.0, true);
        }
    }

    private async Task<(double? Confidence, bool Exists)> ResolveIdAsync<T>(
        IReadOnlyDictionary<string, string> arguments,
        string argumentName,
        Dictionary<string, (double Score, int TiedAtTop)>? candidates,
        Func<string, Task<SystemsResult<T>>> fetch)
    {
        if (!arguments.TryGetValue(argumentName, out string? id) || string.IsNullOrWhiteSpace(id))
        {
            return (null, false);
        }

        id = id.Trim();
        if (id.StartsWith("PENDING-", StringComparison.OrdinalIgnoreCase))
        {
            return (1.0, true);
        }

        double? confidence = null;
        bool? exists = null;
        lock (_gate)
        {
            if (candidates is not null && candidates.TryGetValue(id, out var candidate))
            {
                confidence = candidate.TiedAtTop > 1 ? candidate.Score / candidate.TiedAtTop : candidate.Score;
            }

            if (_lookups.TryGetValue(id, out bool looked))
            {
                exists = looked;
                confidence ??= looked ? 1.0 : 0.0;
            }
        }

        if (exists is null)
        {
            var result = await fetch(id);
            exists = result.IsSuccess;
            lock (_gate)
            {
                _lookups[id] = exists.Value;
            }
        }

        return (confidence, exists.Value);
    }

    private bool ArgumentsDerivedFromAttachment(IReadOnlyDictionary<string, string> arguments)
    {
        if (Report.Attachments.Count == 0)
        {
            return false;
        }

        string attachments = string.Join('\n', Report.Attachments.Select(a => a.Content));
        string body = Report.Subject + "\n" + Report.Body;
        foreach ((string name, string value) in arguments)
        {
            if (FreeTextArguments.Contains(name) || string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            string trimmed = value.Trim();
            bool numeric = trimmed.All(c => char.IsDigit(c) || c == '.' || c == ',');
            if (trimmed.Length < 3 || (numeric && trimmed.Length < 4))
            {
                continue;
            }

            var pattern = new Regex(@"(?<![\p{L}\p{Nd}])" + Regex.Escape(trimmed) + @"(?![\p{L}\p{Nd}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            if (pattern.IsMatch(attachments) && !pattern.IsMatch(body))
            {
                return true;
            }
        }

        return false;
    }

    private void RecordCandidates(Dictionary<string, (double Score, int TiedAtTop)> target, IEnumerable<(string Id, double Score)> candidates)
    {
        var list = candidates.ToList();
        if (list.Count == 0)
        {
            return;
        }

        double top = list.Max(c => c.Score);
        int tied = list.Count(c => Math.Abs(c.Score - top) < 0.0005);
        lock (_gate)
        {
            foreach ((string id, double score) in list)
            {
                int tiedAtTop = Math.Abs(score - top) < 0.0005 ? tied : 1;
                if (!target.TryGetValue(id, out var existing) || existing.Score < score || (Math.Abs(existing.Score - score) < 0.0005 && tiedAtTop < existing.TiedAtTop))
                {
                    target[id] = (score, tiedAtTop);
                }
            }
        }
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "...";

    private static readonly HashSet<string> FreeTextArguments = new(StringComparer.OrdinalIgnoreCase)
    {
        "summary", "note", "reason", "body", "question", "subject", "basis", "incident_type", "status", RiskFeatures.TotalAmountArgument, "unit_price_nok",
    };
}
