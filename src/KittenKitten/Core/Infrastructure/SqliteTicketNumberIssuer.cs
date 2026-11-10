using System.Globalization;
using System.Numerics;
using MeOwVERsE.KittenKitten.Core.Domain;

namespace MeOwVERsE.KittenKitten.Core.Infrastructure;

public sealed class SqliteTicketNumberIssuer(SqliteTicketingDatabase database) : ITicketNumberIssuer
{
    public TicketId Next(string prefix)
    {
        TicketId.ValidatePrefix(prefix);
        return database.Run(() =>
        {
            var key = "ticket_number:" + prefix;
            using var counter = database.Command("SELECT value FROM meta WHERE key=$key", ("$key", key));
            var last = BigInteger.Parse((string?)counter.ExecuteScalar() ?? "0", CultureInfo.InvariantCulture);
            // Direct repository writes/imports must not cause the issuer to reuse an existing number.
            using (var existing = database.Command("SELECT ticket_id FROM tickets WHERE substr(ticket_id,1,length($prefix))=$prefix", ("$prefix", prefix)))
            using (var reader = existing.ExecuteReader())
                while (reader.Read())
                    last = BigInteger.Max(last, BigInteger.Parse(reader.GetString(0)[prefix.Length..], CultureInfo.InvariantCulture));
            var next = last + 1;
            database.Execute("INSERT INTO meta(key,value) VALUES($key,$value) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
                ("$key", key), ("$value", next.ToString(CultureInfo.InvariantCulture)));
            return new TicketId(prefix + next.ToString("D4", CultureInfo.InvariantCulture));
        });
    }
}
