using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using static MeOwVERsE.KittenKitten.Core.Infrastructure.SqliteTicketingDatabase;

namespace MeOwVERsE.KittenKitten.Vcs.Infrastructure;

/// <summary>Persists the external references of tickets (ISSUE-BRIDGE-1). The registration is
/// idempotent: the same (service, repository, number, role) on the same ticket keeps the
/// reference that is already there.</summary>
public sealed class SqliteExternalRefStore(SqliteTicketingDatabase database) : IExternalRefStore
{
    public ExternalRef Register(ExternalRef reference) => database.Run(() =>
    {
        ArgumentNullException.ThrowIfNull(reference);
        var repository = reference.Repository.Trim();
        var url = reference.Url.Trim();
        var existing = Find(reference.TicketId, reference.Service, repository, reference.Number, reference.Role);
        // The identity is already registered: the stored reference stays as it is.
        if (existing is not null) return existing;
        database.Execute("""
            INSERT INTO external_refs(ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at)
            VALUES($id,$ticket,$service,$repository,$number,$url,$role,$actor,$created)
            """, ("$id", reference.RefId.ToString("D")), ("$ticket", reference.TicketId.Value),
            ("$service", ExternalRefTokens.ServiceToken(reference.Service)), ("$repository", repository),
            ("$number", reference.Number), ("$url", url),
            ("$role", ExternalRefTokens.RoleToken(reference.Role)),
            ("$actor", reference.RegisteredBy.Value), ("$created", Utc(reference.CreatedAt)));
        return reference with { Repository = repository, Url = url };
    });

    public IReadOnlyList<ExternalRef> GetByTicket(TicketId ticketId) => database.Run(() =>
        Read("ticket_id=$id", ticketId.Value));

    public IReadOnlyList<TicketId> FindTickets(VcsHost service, string repository, int number) => database.Run(() =>
    {
        using var command = database.Command("""
            SELECT DISTINCT ticket_id FROM external_refs
            WHERE service=$service AND repository=$repository AND number=$number ORDER BY rowid
            """, ("$service", ExternalRefTokens.ServiceToken(service)),
            ("$repository", repository.Trim()), ("$number", number));
        using var reader = command.ExecuteReader();
        List<TicketId> result = [];
        while (reader.Read()) result.Add(new(reader.GetString(0)));
        return result.AsReadOnly();
    });

    public ExternalRef? Find(TicketId ticketId, VcsHost service, string repository, int number, ExternalRefRole role) =>
        database.Run(() => Read("ticket_id=$id AND service=$service AND repository=$repository AND number=$number AND role=$role",
            ticketId.Value, ExternalRefTokens.ServiceToken(service), repository.Trim(), number, ExternalRefTokens.RoleToken(role)).SingleOrDefault());

    private IReadOnlyList<ExternalRef> Read(string predicate, string ticketId,
        string? service = null, string? repository = null, int? number = null, string? role = null)
    {
        var parameters = new List<(string, object?)> { ("$id", ticketId) };
        if (service is not null) parameters.Add(("$service", service));
        if (repository is not null) parameters.Add(("$repository", repository));
        if (number is not null) parameters.Add(("$number", number));
        if (role is not null) parameters.Add(("$role", role));
        using var command = database.Command("""
            SELECT ref_id,ticket_id,service,repository,number,url,role,registered_by,created_at FROM external_refs WHERE
            """ + " " + predicate + " ORDER BY rowid", parameters.ToArray());
        using var reader = command.ExecuteReader();
        List<ExternalRef> result = [];
        while (reader.Read()) result.Add(new(Guid.Parse(reader.GetString(0)), new(reader.GetString(1)),
            ExternalRefTokens.ParseService(reader.GetString(2)), reader.GetString(3),
            (int)reader.GetInt64(4), reader.GetString(5), ExternalRefTokens.ParseRole(reader.GetString(6)),
            new(reader.GetString(7)), Time(reader.GetString(8))));
        return result.AsReadOnly();
    }
}
