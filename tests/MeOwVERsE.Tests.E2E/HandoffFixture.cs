using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace MeOwVERsE.Tests.E2E;

internal static class HandoffFixture
{
    public static void SeedInputs(string connection, string mewMew, TicketId ticket)
    {
        Directory.CreateDirectory(mewMew);
        File.WriteAllText(Path.Combine(mewMew, "audit-instruction.md"), "Audit the ticket against its instruction and report evidence.");
        File.WriteAllText(Path.Combine(mewMew, "audit-archive.zip"), "fixture archive evidence");
        using var db = new SqliteConnection(connection); db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            UPDATE tickets SET instruction_ref=COALESCE(instruction_ref,'audit-instruction.md') WHERE ticket_id=$ticket;
            INSERT INTO archives(archive_id,ticket_id,seq,action_kind,zip_path,zip_hash,manifest_ref,created_at)
                SELECT $id,$ticket,1,'handoff_fixture','audit-archive.zip','hash','manifest.json','2026-11-20T00:00:00Z' WHERE NOT EXISTS(SELECT 1 FROM archives);
            """;
        command.Parameters.AddWithValue("$ticket", ticket.Value);
        command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString("D"));
        command.ExecuteNonQuery();
    }

    public static async Task<GeneratedHandoff> Generate(ServiceProvider provider, string root, TicketId ticket, ActorId actor) =>
        await provider.GetRequiredService<HandoffService>().GenerateAsync(ticket, actor, Path.Combine(root, "handoff-" + Guid.NewGuid().ToString("N")));

    public static async Task Confirm(ServiceProvider provider, string root, TicketId ticket, ActorId actor, string session)
    {
        var handoff = await Generate(provider, root, ticket, actor);
        provider.GetRequiredService<HandoffService>().Confirm(handoff.Directory, actor, session,
            "Reviewed the purpose, principles, instruction, report evidence and resume point.");
    }
}
