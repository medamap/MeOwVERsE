using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using MeOwVERsE.Common.Application;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using MeOwVERsE.KittenKitten.Verification.Domain;
using MeOwVERsE.KittenKitten.Archive.Application;
using MeOwVERsE.KittenKitten.Archive.Domain;
using MeOwVERsE.Nyajesty.Board.Application;
using MeOwVERsE.Nyajesty.Board.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class NyajestyTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "kkt0404-" + Guid.NewGuid().ToString("N"));
    private ServiceProvider provider = null!;
    private readonly ActorId boss = new("boss");
    private TicketingService Tickets => provider.GetRequiredService<TicketingService>();
    private IBoardApi Api => provider.GetRequiredService<IBoardApi>();
    private string Database => "Data Source=" + Path.Combine(root, "project.db");

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(root, "MewMew"));
        var services = new ServiceCollection();
        services.AddNyajestyBoard(Database, root, Path.Combine(root, "MewMew"))
            .AddContextFiles(Database, root, Path.Combine(root, "MewMew"));
        provider = services.BuildServiceProvider();
        provider.GetRequiredService<RegistryService>().RegisterActor(new(boss, "Boss", ActorKind.Human,
            DateTimeOffset.UtcNow, state: ActorState.Active, isBoss: true));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await provider.DisposeAsync();
        Directory.Delete(root, true);
    }

    [Fact]
    public async Task BoardWaitsForActualPredecessorAndRebuildsOnlyCommittedChanges()
    {
        var model = provider.GetRequiredService<BoardReadModel>();
        var hub = new CentralHub(); hub.Register(model); await hub.InitializeAsync();
        var first = Tickets.RegisterTicket("predecessor", boss).Value!;
        var second = Tickets.RegisterTicket("searchable successor", boss, TicketKind.Survey, boss).Value!;
        Assert.True(Tickets.AddRelation(second.Id, first.Id, RelationKind.Blocks, boss).Success);
        await Until(() => model.Snapshot.Cards.Any(c => c.Id == second.Id.Value && c.WaitingFor.Length == 1));
        var card = model.Snapshot.Cards.Single(c => c.Id == second.Id.Value);
        Assert.Equal([first.Id.Value], card.WaitingFor);
        Assert.True(new BoardFilter("new", "boss", "survey", "SEARCHABLE").Matches(card));
        Assert.False(new BoardFilter(Kind: "implement").Matches(card));
        Assert.False(Api.Get(second.Id.Value).Transitions.Single(o => o.Target == "ready").Enabled);
        var grant = provider.GetRequiredService<TicketCommandService>().Grant(boss, "predecessor audited");
        Api.Execute(first.Id.Value, new("force", "accepted", "approved", grant.AuthorizationId));
        await Until(() => model.Snapshot.Cards.Any(c => c.Id == second.Id.Value && c.WaitingFor.Length == 0));
        Assert.True(Api.Get(second.Id.Value).Transitions.Single(o => o.Target == "ready").Enabled);
        Assert.Empty(Api.Get(first.Id.Value).Authorizations);
        Assert.Throws<InvalidOperationException>(() => Api.Execute(second.Id.Value, new("force", "accepted", "reuse", grant.AuthorizationId)));
        var events = provider.GetRequiredService<ITicketEventStore>();
        var rolledBack = Guid.NewGuid();
        using (provider.GetRequiredService<ITicketingTransaction>().Begin())
            events.Append(new(rolledBack, DateTimeOffset.UtcNow, boss, second.Id, TicketEventKind.StatusChanged, IsManual: true));
        Assert.DoesNotContain(events.GetAll(), e => e.EventId == rolledBack);
        Assert.All(model.Snapshot.ManualOperations, e => Assert.NotEqual(rolledBack.ToString(), e.EventId));
    }

    [Fact]
    public void EveryPanelTransitionMatchesTableIncludingHoldAndResumeContext()
    {
        var ticket = Tickets.RegisterTicket("panel", boss).Value!;
        foreach (var status in Enum.GetValues<TicketStatus>())
        {
            if (provider.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.Status != status)
            {
                var grant = provider.GetRequiredService<TicketCommandService>().Grant(boss, "test state");
                Api.Execute(ticket.Id.Value, new("force", status.ToWireName(), "test state", grant.AuthorizationId));
            }
            var detail = Api.Get(ticket.Id.Value);
            foreach (var option in detail.Transitions)
            {
                var to = Enum.GetValues<TicketStatus>().Single(t => t.ToWireName() == option.Target);
                var permission = TicketTransitions.GetPermission(status, to);
                var previous = provider.GetRequiredService<ITicketRepository>().Get(ticket.Id)!.PreviousStatus;
                var expected = to != TicketStatus.Accepted && (permission is TransitionPermission.Allowed or TransitionPermission.ResumeRequired ||
                    permission == TransitionPermission.PreviousStatusRequired && to == previous);
                Assert.Equal(expected, option.Enabled);
            }
        }
        var hold = Tickets.RegisterTicket("hold", boss).Value!;
        Api.Execute(hold.Id.Value, new("transition", "ready", "ready"));
        Api.Execute(hold.Id.Value, new("transition", "on_hold", "waiting"));
        Assert.True(Api.Get(hold.Id.Value).Transitions.Single(o => o.Target == "ready").Enabled);
        Assert.False(Api.Get(hold.Id.Value).Transitions.Single(o => o.Target == "processed").Enabled);
        Api.Execute(hold.Id.Value, new("transition", "ready", "restore"));
        var auth = provider.GetRequiredService<TicketCommandService>().Grant(boss, "resume fixture");
        Api.Execute(hold.Id.Value, new("force", "interrupted", "fixture", auth.AuthorizationId));
        Assert.Throws<InvalidOperationException>(() => Api.Execute(hold.Id.Value, new("transition", "in_progress", "resume")));
        Api.Execute(hold.Id.Value, new("transition", "in_progress", "resume", Session: "session-1"));
        Assert.Throws<InvalidOperationException>(() => Api.Execute(hold.Id.Value, new("transition", "accepted", "bypass")));
    }

    [Fact]
    public void DetailShowsEvidenceAndBossAcceptanceUsesSignedManualPath()
    {
        File.WriteAllText(Path.Combine(root, "MewMew", "instruction.md"), "instruction evidence");
        File.WriteAllText(Path.Combine(root, "MewMew", "report.md"), "report evidence");
        var ticket = Tickets.RegisterTicket("detail", boss, instructionRef: "instruction.md").Value!;
        var now = DateTimeOffset.UtcNow;
        provider.GetRequiredService<MeOwVERsE.KittenKitten.AgentDispatch.Domain.ISessionRepository>().Create(new(
            Guid.NewGuid(), "external-session", ticket.Id, boss, MeOwVERsE.KittenKitten.Common.Domain.CliKind.Fake,
            "recorded-model", now, "test capture"));
        provider.GetRequiredService<IReportRepository>().Save(new(Guid.NewGuid(), ticket.Id, 1, "report.md",
            [new FileExistsClaim("absent")], boss, now), [new(Guid.NewGuid(), 0, false, "false", now)]);
        var judgment = provider.GetRequiredService<JudgmentService>();
        var rejected = judgment.RecordVerdict(new(Guid.NewGuid(), ticket.Id, VerdictStage.FinalAudit,
            VerdictDecision.Reject, "missing", "fix", boss, "human", "audit", now, reasonLocation: "report:1"));
        Assert.Equal(1, Api.List().Cards.Single().RejectCount);
        judgment.RecordVerdict(new(Guid.NewGuid(), ticket.Id, VerdictStage.FinalAudit, VerdictDecision.Accept,
            null, "fixed", boss, "human", "audit2", now, rejected.Verdict.VerdictId));
        provider.GetRequiredService<ZipDeKure>().BuildArchive(ticket.Id, "test", [new ArchiveSourceFile("report.md", Path.Combine(root, "MewMew", "report.md"))]);
        var detail = Api.Get(ticket.Id.Value);
        Assert.Contains(detail.Sections, s => s.Content.Contains("instruction evidence"));
        Assert.Contains(detail.Sections, s => s.Title == "セッション履歴" && s.Content.Contains("recorded-model") && s.Content.Contains("external-session"));
        using var sessionHistory = JsonDocument.Parse(detail.Sections.Single(s => s.Title == "セッション履歴").Content);
        Assert.False(string.IsNullOrWhiteSpace(sessionHistory.RootElement[0].GetProperty("ExternalSessionPk").GetString()));
        Assert.Equal(1, sessionHistory.RootElement[0].GetProperty("AttemptNo").GetInt32());
        Assert.Contains(detail.Sections, s => s.Content.Contains("report evidence"));
        Assert.Contains(detail.Sections, s => s.Content.Contains("不一致"));
        Assert.Contains(detail.Sections, s => s.Content.Contains(rejected.Verdict.VerdictId.ToString()));
        Assert.Contains(detail.Sections, s => s.Title.StartsWith("manifest ") && s.Content.Contains("report.md"));
        Assert.False(detail.CanAccept);
        Assert.Throws<InvalidOperationException>(() => Api.Execute(ticket.Id.Value, new("accept", "", "too soon")));
        var grant = provider.GetRequiredService<TicketCommandService>().Grant(boss, "audit fixture");
        Api.Execute(ticket.Id.Value, new("force", "in_review", "fixture", grant.AuthorizationId));
        Assert.True(Api.Get(ticket.Id.Value).CanAccept);
        Api.Execute(ticket.Id.Value, new("accept", "", "final", Session: "boss-session"));
        var accepted = provider.GetRequiredService<ITicketEventStore>().GetAll().Last(e => e.To == TicketStatus.Accepted);
        Assert.True(accepted.IsManual); Assert.Equal(boss, accepted.ActorId);
        Assert.Equal("boss-session", accepted.SessionRef);
        Assert.True(judgment.VerifyChain(ticket.Id).IsValid);
        Assert.False(Api.Get(ticket.Id.Value).CanCancel);
    }

    [Fact(DisplayName = "T-E2E06: HTTP manual transition → context/banner/Doctor → acknowledge clears all three")]
    public async Task HttpManualOperationPropagatesToContextAndBannerWithLocalhostEnforced()
    {
        var ticket = Tickets.RegisterTicket("<script>unsafe</script>", boss).Value!;
        var delegation = provider.GetRequiredService<DelegationService>().Grant(boss, root, null,
            [DelegatedOperation.Force], DateTimeOffset.UtcNow.AddHours(1), "HTTP banner test");
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start(); var port = ((IPEndPoint)socket.LocalEndpoint).Port; socket.Stop();
        var source = new DirectoryInfo(AppContext.BaseDirectory);
        while (source is not null && !File.Exists(Path.Combine(source.FullName, "MeOwVERsE.sln"))) source = source.Parent;
        Assert.NotNull(source);
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var host = Path.Combine(source.FullName, "src", "Host", "bin", configuration, "net10.0", "MeOwVERsE.Host.dll");
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var arg in new[] { host, "--db", Path.Combine(root, "project.db"), "--workspace", root, "--mew-mew", "MewMew", "--port", port.ToString(), "--urls", "http://0.0.0.0:59999", "--Kestrel:Endpoints:External:Url", "http://0.0.0.0:59998" }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = new() };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://localhost:{port}"), Timeout = TimeSpan.FromSeconds(2) };
            await Until(async () => { try { return (await client.GetAsync("/api/board")).IsSuccessStatusCode; } catch (HttpRequestException) { return false; } });
            var board = await client.GetStringAsync("/");
            Assert.Contains("&lt;script&gt;unsafe&lt;/script&gt;", board);
            Assert.Contains("id=delegations role=status", board);
            Assert.Contains("包括委任中", board); Assert.Contains(delegation.Id, board);
            provider.GetRequiredService<DelegationService>().Revoke(delegation.Id, boss);
            await Until(async () =>
            {
                using var delegationSnapshot = JsonDocument.Parse(await client.GetStringAsync("/api/board"));
                return delegationSnapshot.RootElement.GetProperty("delegations").GetArrayLength() == 0;
            });
            Assert.DoesNotContain(delegation.Id, await client.GetStringAsync("/"));
            Assert.DoesNotContain("<script>unsafe</script>", board);
            var detail = await client.GetStringAsync("/tickets/" + ticket.Id.Value);
            var token = WebUtility.HtmlDecode(Regex.Match(detail, "name='__RequestVerificationToken' value='([^']+)'").Groups[1].Value);
            Assert.NotEmpty(token);
            using var forged = await client.PostAsync($"/tickets/{ticket.Id.Value}/operations", new FormUrlEncodedContent(new Dictionary<string, string> { ["action"] = "transition", ["target"] = "ready", ["reason"] = "forged" }));
            Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
            using var response = await client.PostAsync($"/tickets/{ticket.Id.Value}/operations", new FormUrlEncodedContent(new Dictionary<string, string> {
                ["__RequestVerificationToken"] = token, ["action"] = "transition", ["target"] = "ready", ["reason"] = "boss via Nyajesty" }));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            await Until(async () =>
            {
                using var snapshot = JsonDocument.Parse(await client.GetStringAsync("/api/board"));
                return snapshot.RootElement.GetProperty("cards")[0].GetProperty("status").GetString() == "ready" &&
                    snapshot.RootElement.GetProperty("manualOperations").GetArrayLength() == 1;
            });
            var changed = provider.GetRequiredService<ITicketEventStore>().GetAll().Last();
            Assert.Equal(boss, changed.ActorId); Assert.True(changed.IsManual);
            await Until(() => File.ReadAllText(Path.Combine(root, "ContextFiles", "30_open_items.md")).Contains(changed.EventId.ToString()));
            var context = File.ReadAllText(Path.Combine(root, "ContextFiles", "30_open_items.md"));
            Assert.Contains("未確認の手動操作の有無: あり", context);
            board = await client.GetStringAsync("/");
            Assert.Contains("未確認の手動操作: 1件", board);
            Assert.Contains(changed.EventId.ToString(), await client.GetStringAsync("/tickets/" + ticket.Id.Value));
            var doctor = await client.GetStringAsync("/doctor");
            Assert.Contains(changed.EventId.ToString(), doctor);
            var doctorToken = WebUtility.HtmlDecode(Regex.Match(doctor, "name='__RequestVerificationToken' value='([^']+)'").Groups[1].Value);
            using var forgedAck = await client.PostAsync("/doctor", new FormUrlEncodedContent(new Dictionary<string, string> {
                ["action"] = "acknowledge", ["actor"] = "boss", ["event"] = changed.EventId.ToString() }));
            Assert.Equal(HttpStatusCode.BadRequest, forgedAck.StatusCode);
            using var ack = await client.PostAsync("/doctor", new FormUrlEncodedContent(new Dictionary<string, string> {
                ["__RequestVerificationToken"] = doctorToken, ["action"] = "acknowledge", ["actor"] = "boss", ["event"] = changed.EventId.ToString() }));
            Assert.Equal(HttpStatusCode.OK, ack.StatusCode);
            await Until(async () =>
            {
                using var snapshot = JsonDocument.Parse(await client.GetStringAsync("/api/board"));
                return snapshot.RootElement.GetProperty("manualOperations").GetArrayLength() == 0;
            });
            Assert.Contains("未確認の手動操作の有無: なし", File.ReadAllText(Path.Combine(root, "ContextFiles", "30_open_items.md")));
            Assert.Contains("id=manual role=alert hidden", await client.GetStringAsync("/"));
            Assert.DoesNotContain("name=event", await client.GetStringAsync("/doctor"));
            var preview = await client.GetStringAsync("/consultation");
            Assert.Contains("generated_at:", preview); Assert.Contains("last_event_id:", preview);
            Assert.Contains("30_open_items.md", preview);
            var previewToken = WebUtility.HtmlDecode(Regex.Match(preview, "name='__RequestVerificationToken' value='([^']+)'").Groups[1].Value);
            var previousContext = File.ReadAllText(Path.Combine(root, "ContextFiles", "00_purpose.md"));
            using var regenerate = await client.PostAsync("/consultation", new FormUrlEncodedContent(new Dictionary<string, string> {
                ["__RequestVerificationToken"] = previewToken, ["action"] = "regenerate" }));
            Assert.Equal(HttpStatusCode.OK, regenerate.StatusCode);
            Assert.NotEqual(previousContext, File.ReadAllText(Path.Combine(root, "ContextFiles", "00_purpose.md")));
            foreach (var importance in new[] { "Low", "Critical" })
            {
                using var note = await client.PostAsync("/consultation", new FormUrlEncodedContent(new Dictionary<string, string> {
                    ["__RequestVerificationToken"] = previewToken, ["action"] = "append_note", ["actor"] = "boss",
                    ["body"] = importance + " <script>note</script>", ["importance"] = importance }));
                Assert.Equal(HttpStatusCode.OK, note.StatusCode);
            }
            var notes = await client.GetStringAsync("/consultation");
            Assert.Contains("Critical &lt;script&gt;note&lt;/script&gt;", notes);
            Assert.DoesNotContain("<script>note</script>", notes);
            var memorySection = notes[notes.IndexOf("MemoryItem（重要度順）", StringComparison.Ordinal)..];
            Assert.True(memorySection.IndexOf("Critical &lt;script&gt;", StringComparison.Ordinal) < memorySection.IndexOf("Low &lt;script&gt;", StringComparison.Ordinal));
            Assert.Contains("目的", await client.GetStringAsync("/handoff"));
            using var badHost = new HttpRequestMessage(HttpMethod.Get, "/"); badHost.Headers.Host = "external.example";
            Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(badHost)).StatusCode);
            // Another process's commit is reconciled by the read model's fallback poller.
            Tickets.RegisterTicket("external CLI equivalent", boss);
            await Until(async () => (await client.GetStringAsync("/api/board")).Contains("external CLI equivalent"));
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            var log = await stdout + await stderr;
            Assert.True(log.Contains($"http://localhost:{port}"), "Host startup log: " + log);
            Assert.DoesNotContain("Now listening on: http://0.0.0.0", log);
        }
    }

    private static Task Until(Func<bool> predicate) => Until(() => Task.FromResult(predicate()));
    private static async Task Until(Func<Task<bool>> predicate)
    {
        var timeout = Stopwatch.StartNew();
        while (!await predicate())
        {
            Assert.True(timeout.Elapsed < TimeSpan.FromSeconds(15), "Timed out waiting for committed state.");
            await Task.Delay(50);
        }
    }
}
