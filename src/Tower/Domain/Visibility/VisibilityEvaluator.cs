using MeOwVERsE.Tower.Domain.Scope;

namespace MeOwVERsE.Tower.Domain.Visibility;

/// <summary>
/// The evaluation of the visibility rules (spec 9.3, domain design 5).
/// The evaluation order is by specificity: an individual ticket beats a label, a label beats a
/// milestone, a milestone beats a domain, and the default of the repository beats nothing. The
/// first matching level wins. When several rules match at the winning level, private wins: that
/// is the safe side. The default of the repository is private.
/// A node without a domain rule inherits the rule of the closest ancestor domain. This is how
/// the publication flag of a domain is realized (domain design 5). The inheritance is the
/// evaluation order itself: the domain is one step of the specificity ladder, so the closest
/// ancestor is the one that matches first.
/// </summary>
public sealed class VisibilityEvaluator
{
    /// <summary>
    /// The evaluation order. The first matching level wins.
    /// </summary>
    public static readonly IReadOnlyList<string> Order = new[]
    {
        VisibilitySubject.TypeTicket,
        VisibilitySubject.TypeLabel,
        VisibilitySubject.TypeMilestone,
        VisibilitySubject.TypeDomain
    };

    /// <summary>
    /// Creates an evaluator for a subject.
    /// </summary>
    /// <param name="subjectType">The kind of the subject.</param>
    /// <param name="subjectValue">The identity of the subject.</param>
    /// <param name="domainId">The domain the subject lives in, when it has one.</param>
    /// <param name="label">The label of the subject, when it has one.</param>
    /// <param name="milestone">The milestone of the subject, when it has one.</param>
    public VisibilityEvaluator(string subjectType, string subjectValue, string? domainId = null,
        string? label = null, string? milestone = null)
    {
        SubjectType = subjectType;
        SubjectValue = subjectValue;
        DomainId = domainId;
        Label = label;
        Milestone = milestone;
    }

    /// <summary>The kind of the subject.</summary>
    public string SubjectType { get; }

    /// <summary>The identity of the subject.</summary>
    public string SubjectValue { get; }

    /// <summary>The domain the subject lives in, when it has one.</summary>
    public string? DomainId { get; }

    /// <summary>The label of the subject, when it has one.</summary>
    public string? Label { get; }

    /// <summary>The milestone of the subject, when it has one.</summary>
    public string? Milestone { get; }

    /// <summary>
    /// Evaluates the rules against the subject.
    /// </summary>
    /// <param name="rules">The rules the evaluation considers.</param>
    /// <param name="tree">The domain tree, used for the inheritance from the ancestors.</param>
    public (string Value, bool Visible) Evaluate(IReadOnlyList<VisibilityRule> rules, DomainTree tree)
    {
        foreach (var level in Order)
        {
            var candidate = CandidateOf(level);
            if (candidate is null) continue;
            var matches = Matching(rules, level, candidate);
            if (matches.Count == 0) continue;
            return Decide(matches);
        }

        // A node without a domain rule falls back to the closest ancestor domain.
        if (DomainId is not null)
        {
            foreach (var ancestorId in tree.AncestorsOf(DomainId))
            {
                var matches = Matching(rules, VisibilitySubject.TypeDomain, ancestorId);
                if (matches.Count == 0) continue;
                return Decide(matches);
            }
        }

        return (VisibilityRule.ValuePrivate, false);
    }

    /// <summary>
    /// The value of the subject at one level of the ladder, or null when the subject has none.
    /// </summary>
    private string? CandidateOf(string level) => level switch
    {
        VisibilitySubject.TypeTicket => SubjectType == VisibilitySubject.TypeTicket ? SubjectValue : null,
        VisibilitySubject.TypeLabel => Label,
        VisibilitySubject.TypeMilestone => Milestone,
        VisibilitySubject.TypeDomain => DomainId,
        _ => null
    };

    /// <summary>The rules that match the candidate at the given level.</summary>
    private static List<VisibilityRule> Matching(IReadOnlyList<VisibilityRule> rules, string level, string candidate)
    {
        var matches = new List<VisibilityRule>();
        foreach (var rule in rules)
        {
            if (rule.Subject.Type == level && rule.Subject.Value == candidate) matches.Add(rule);
        }
        return matches;
    }

    /// <summary>Decides the outcome of the matching rules. Private wins on a conflict.</summary>
    private static (string Value, bool Visible) Decide(IReadOnlyList<VisibilityRule> matches)
    {
        foreach (var rule in matches)
        {
            if (rule.IsPrivate()) return (VisibilityRule.ValuePrivate, false);
        }
        return (VisibilityRule.ValuePublic, true);
    }
}
