using System.Text;
using System.Text.RegularExpressions;

namespace MeOwVERsE.KittenKitten.Core.Domain;

public sealed record LanguageDetection(string? Language, double Confidence);
public sealed record UserLanguage(string? Language, string Source, double Confidence, DateTimeOffset? DetectedAt)
{
    public string? Line => Language is null ? null : $"User-facing language: {Language} ({(Source == "override" ? "set manually" : "detected from the user's own writing")}).";
    public string WorkerSection => Line is null ? "" : "\n\n# User-facing language\n" + Line +
        $" Write user-facing texts, including report summaries and progress notes, in {Language}.";
}

/// <summary>Conservative script and stopword heuristic; no environment, model or locale dependency.</summary>
public static class UserLanguageDetector
{
    // Size counts scored letters, not bytes. Margin divides by all retained supported-script letters.
    public const int MinimumScoredLetters = 40;
    public const double MinimumWinnerMargin = 0.20;
    public const double MinimumConfidence = 0.60;
    public const int MinimumLatinStopwordHits = 3;
    private static readonly Dictionary<string, HashSet<string>> Stopwords = new()
    {
        ["en"] = Words("the and is are this that with for from your you should have will of to in not be we our"),
        ["fr"] = Words("le la les des une un et est sont dans pour avec sur du au aux ce cette vous nous qui que pas"),
        ["de"] = Words("der die das den dem des ein eine und ist sind mit für von zu auf nicht wir sie diese werden"),
        ["es"] = Words("el la los las un una y es son en para con por del al que este esta usted nosotros no"),
        ["pt"] = Words("o a os as um uma e é são em para com por do da dos das que este esta não você nós"),
        ["it"] = Words("il lo la gli le un una e è sono di del della per con che questo questa non noi voi"),
        ["nl"] = Words("de het een en is zijn voor met van op dat dit niet wij deze wordt als naar bij")
    };
    private static HashSet<string> Words(string words) => new(words.Split(' '), StringComparer.Ordinal);
    public static string Strip(string text)
    {
        text = Regex.Replace(text, @"(?ms)^\s*(`{3,}|~{3,})[^\n]*\n.*?(?:^\s*\1[^\n]*(?:\n|$)|\z)", " ");
        text = Regex.Replace(text, @"`+[^`\n]*`+", " ");
        text = Regex.Replace(text, @"(?:https?://|www\.)\S+", " ", RegexOptions.IgnoreCase);
        // Identifiers, paths, hashes, flags and code tokens do not provide linguistic evidence.
        return Regex.Replace(text, @"[\p{L}\p{N}_./:#@$\\<>+=-]+", m =>
        {
            var token = m.Value.TrimEnd('.');
            if (token.Any(char.IsDigit) || token.IndexOfAny("_/\\:#@$<>+=-".ToCharArray()) >= 0 ||
                token.Contains('.') || Regex.IsMatch(token, "[a-z][A-Z]") ||
                (token.Length >= 8 && token.All(Uri.IsHexDigit)) || (token.Length > 1 && token.All(c => c is >= 'A' and <= 'Z'))) return " ";
            return token;
        });
    }
    public static LanguageDetection Detect(IEnumerable<string> samples)
    {
        var scores = new Dictionary<string, double>(StringComparer.Ordinal);
        var latin = new StringBuilder();
        var retained = 0;
        void Add(string key, double amount) => scores[key] = scores.GetValueOrDefault(key) + amount;
        foreach (var sample in samples)
        {
            latin.Append(' ');
            var text = Strip(sample).Normalize(NormalizationForm.FormC);
            var kana = text.EnumerateRunes().Any(r => r.Value is >= 0x3040 and <= 0x30ff or >= 0xff66 and <= 0xff9d);
            foreach (var rune in text.EnumerateRunes())
            {
                if (!Rune.IsLetter(rune)) { latin.Append(' '); continue; }
                var n = rune.Value;
                var language = n switch
                {
                    >= 0x3040 and <= 0x30ff or >= 0xff66 and <= 0xff9d => "ja",
                    >= 0x3400 and <= 0x9fff or >= 0x20000 and <= 0x323af => kana ? "ja" : "zh",
                    >= 0x1100 and <= 0x11ff or >= 0x3130 and <= 0x318f or >= 0xac00 and <= 0xd7af => "ko",
                    >= 0x400 and <= 0x52f => "ru",
                    >= 0x600 and <= 0x6ff or >= 0x750 and <= 0x77f => "ar",
                    >= 0x900 and <= 0x97f => "hi",
                    >= 0x370 and <= 0x3ff or >= 0x1f00 and <= 0x1fff => "el",
                    >= 0x590 and <= 0x5ff => "he",
                    _ => null
                };
                if (language is not null) { Add(language, 1); retained++; latin.Append(' '); }
                else if (n is >= 0x41 and <= 0x24f) { latin.Append(rune.ToString()); retained++; }
                else latin.Append(' ');
            }
        }
        var tokens = Regex.Matches(latin.ToString().ToLowerInvariant(), @"\p{L}+").Select(m => m.Value).ToArray();
        var hits = Stopwords.ToDictionary(p => p.Key, p => (double)tokens.Count(p.Value.Contains));
        var stopHits = hits.Values.Sum();
        foreach (var token in tokens)
        {
            foreach (var (language, hints) in new[] { ("fr", "àâçéèêëîïôùûÿœ"), ("de", "äöüß"), ("es", "ñ¿¡"), ("pt", "ãõ"), ("it", "ìò") })
                hits[language] += token.Count(hints.Contains) * 0.5;
        }
        if (stopHits >= MinimumLatinStopwordHits)
        {
            var total = hits.Values.Sum();
            var letters = tokens.Sum(t => t.Length);
            foreach (var (language, hit) in hits) Add(language, letters * hit / total);
        }
        if (scores.Values.Sum() < MinimumScoredLetters || scores.Count == 0) return new(null, 0);
        var ranked = scores.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).ToArray();
        var confidence = ranked[0].Value / retained;
        var margin = (ranked[0].Value - (ranked.Length > 1 ? ranked[1].Value : 0)) / retained;
        return confidence >= MinimumConfidence && margin + 1e-12 >= MinimumWinnerMargin
            ? new(ranked[0].Key, confidence) : new(null, confidence);
    }
}

public sealed record LanguageSample(string Id, string Text);
public interface IUserLanguageStore
{
    UserLanguage Read();
    string? Watermark { get; }
    IReadOnlyList<LanguageSample> Samples();
    void Save(UserLanguage value, string? watermark);
    void SetPlan(string prompt, ActorId boss);
}
