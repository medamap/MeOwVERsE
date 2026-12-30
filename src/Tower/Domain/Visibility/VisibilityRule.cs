namespace MeOwVERsE.Tower.Domain.Visibility;

/// <summary>
/// One visibility rule: a declaration that a subject is public or private (spec 9.3).
/// The rules are kept as ledger entries. This type is the evaluated form of such an entry.
/// </summary>
public sealed class VisibilityRule
{
    public const string ValuePublic = "public";
    public const string ValuePrivate = "private";

    /// <summary>
    /// Creates a rule.
    /// </summary>
    /// <param name="subject">The subject the rule is about.</param>
    /// <param name="value">The value of the rule.</param>
    public VisibilityRule(VisibilitySubject subject, string value)
    {
        Subject = subject;
        Value = value;
    }

    /// <summary>The subject the rule is about.</summary>
    public VisibilitySubject Subject { get; }

    /// <summary>The value of the rule.</summary>
    public string Value { get; }

    /// <summary>Whether the rule publishes the subject.</summary>
    public bool IsPublic() => Value == ValuePublic;

    /// <summary>Whether the rule keeps the subject private.</summary>
    public bool IsPrivate() => Value == ValuePrivate;
}
