using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Application;

public sealed class UserLanguageService(IUserLanguageStore store, IGuidanceStore actors, ITicketingTransaction transactions, IClock clock)
{
    public UserLanguage Current => store.Read();
    public UserLanguage Refresh(bool force = false)
    {
        using var tx = transactions.Begin();
        var value = RefreshCore(force);
        tx.Commit(); return value;
    }
    private UserLanguage RefreshCore(bool force)
    {
        var current = store.Read();
        if (current.Source == "override") return current;
        var samples = store.Samples().OrderBy(s => s.Id, StringComparer.Ordinal).ToArray();
        var watermark = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(samples))));
        if (!force && store.Watermark == watermark) return current;
        var detected = UserLanguageDetector.Detect(samples.Select(s => s.Text));
        var value = new UserLanguage(detected.Language, "detected", detected.Confidence, clock.UtcNow);
        store.Save(value, watermark); return value;
    }
    public UserLanguage Command(ActorId actor, string? code = null, bool detect = false, bool clearOverride = false)
    {
        actors.RequireActor(actor);
        if ((code is null ? 0 : 1) + (detect ? 1 : 0) + (clearOverride ? 1 : 0) > 1)
            throw new ArgumentException("Choose a language code, --detect, or --clear-override.");
        if (code is not null)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(code, "^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8})*$") ||
                !CultureExists(code)) throw new ArgumentException("Expected a recognized language code, such as ja or en.");
            using var tx = transactions.Begin();
            var value = new UserLanguage(code.ToLowerInvariant(), "override", 1, clock.UtcNow);
            store.Save(value, null); tx.Commit(); return value;
        }
        if (clearOverride)
        {
            using var tx = transactions.Begin();
            store.Save(new(null, "detected", 0, null), null);
            var value = RefreshCore(true); tx.Commit(); return value;
        }
        return detect ? Refresh(true) : Current;
    }
    private static bool CultureExists(string code) => System.Globalization.CultureInfo.GetCultures(System.Globalization.CultureTypes.AllCultures)
        .Any(c => c.Name.Equals(code, StringComparison.OrdinalIgnoreCase));
}
