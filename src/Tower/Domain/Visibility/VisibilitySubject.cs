namespace MeOwVERsE.Tower.Domain.Visibility;

/// <summary>
/// The subject of a visibility rule (spec 9.3).
/// The subject is a domain path, a milestone, a label or an individual ticket. The value of the
/// rule is public or private.
/// </summary>
public sealed class VisibilitySubject
{
    public const string TypeTicket = "ticket";
    public const string TypeLabel = "label";
    public const string TypeMilestone = "milestone";
    public const string TypeDomain = "domain";

    /// <summary>
    /// Creates a subject.
    /// </summary>
    /// <param name="type">The kind of the subject.</param>
    /// <param name="value">The identity of the subject.</param>
    public VisibilitySubject(string type, string value)
    {
        Type = type;
        Value = value;
    }

    /// <summary>The kind of the subject.</summary>
    public string Type { get; }

    /// <summary>The identity of the subject.</summary>
    public string Value { get; }
}
