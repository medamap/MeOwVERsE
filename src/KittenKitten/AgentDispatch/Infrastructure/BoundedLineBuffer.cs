namespace MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;

/// <summary>
/// A bounded tail of collected process output. The oldest lines are dropped once either cap
/// is exceeded, so a chatty worker can never grow the retained evidence without limit.
/// Signatures appear at the end of a failure, so the tail is the part worth keeping.
/// </summary>
public sealed class BoundedLineBuffer
{
    /// <summary>The most lines that are kept at once.</summary>
    public const int MaxLines = 200;

    /// <summary>The most characters that are kept at once, counted over the kept lines.</summary>
    public const int MaxCharacters = 65536;

    private readonly Queue<string> lines = new();
    private int characters;

    /// <summary>The kept lines, oldest first.</summary>
    public IReadOnlyList<string> Lines => lines.ToArray();

    /// <summary>The number of characters the kept lines occupy.</summary>
    public int CharacterCount => characters;

    /// <summary>Adds one line, dropping the oldest lines until both caps hold again.</summary>
    public void Add(string line)
    {
        line ??= string.Empty;
        lines.Enqueue(line);
        characters += line.Length;
        while (lines.Count > MaxLines || characters > MaxCharacters)
        {
            var oldest = lines.Dequeue();
            characters -= oldest.Length;
        }
    }
}
