using System.Text.Json;
using MeOwVERsE.Cli.Infrastructure;
using MeOwVERsE.KittenKitten.Core.Infrastructure;
using MeOwVERsE.KittenKitten.Vcs.Application;
using MeOwVERsE.KittenKitten.Vcs.Domain;
using MeOwVERsE.KittenKitten.Vcs.Infrastructure;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Common.Application;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Cli.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.Archive.Application;
using System.Text.Json.Serialization;
using ConsoleAppFramework;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Verification.Application;
using MeOwVERsE.KittenKitten.Verification.Domain;
using MeOwVERsE.KittenKitten.Judgment.Application;
using MeOwVERsE.KittenKitten.Judgment.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using static MeOwVERsE.KittenKitten.Registry.Application.TicketCommandService;

namespace MeOwVERsE.Cli;

public static class Program
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false) }
    };

    private static void ValidatePlanKeys(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return;
        foreach (var property in value.EnumerateObject())
        {
            var expected = JsonNamingPolicy.SnakeCaseLower.ConvertName(property.Name);
            if (property.Name != expected)
                throw new ArgumentException($"Project plan JSON keys must be snake_case; offending key '{property.Name}' (use '{expected}').");
            ValidatePlanKeys(property.Value);
        }
    }

    private static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    // ConsoleAppFramework owns process-wide logging/exit state. Serialize direct entry invocations.
    private static readonly object Gate = new();
    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        lock (Gate) return RunCore(args, output, error).GetAwaiter().GetResult();
    }

    private static async Task<int> RunCore(string[] args, TextWriter output, TextWriter error)
    {
        var json = args.Contains("--json");
        var capture = new CommandErrorCapture();
        CommandErrorFilter.Current.Value = capture;
        var oldExitCode = Environment.ExitCode;
        var oldLog = ConsoleApp.Log;
        var oldError = ConsoleApp.LogError;
        try
        {
            Environment.ExitCode = 0;
            var remaining = new List<string>();
            string? db = Environment.GetEnvironmentVariable("MEOWVERSE_DB"), actorName = null;
            string? workspace = Environment.GetEnvironmentVariable("MEOWVERSE_WORKSPACE");
            string? mewMew = Environment.GetEnvironmentVariable("MEOWVERSE_MEW_MEW");
            string? registryDb = Environment.GetEnvironmentVariable("MEOWVERSE_REGISTRY_DB");
            string prefix = "KKT-";
            string gitCli = "git", githubCli = "gh", gitlabCli = "glab";
            string fakeScript = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh"), fakeScenario = "success";
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == "--json") continue;
                if (args[i] is "--registry-db" or "--db" or "--actor" or "--workspace" or "--mew-mew" or "--fake-script" or "--fake-scenario" or "--git-cli" or "--github-cli" or "--gitlab-cli")
                {
                    var option = args[i];
                    if (++i == args.Length || args[i].StartsWith("--")) throw new ArgumentException($"{option} requires a value.");
                    switch (option)
                    {
                        case "--git-cli": gitCli = args[i]; break;
                        case "--github-cli": githubCli = args[i]; break;
                        case "--gitlab-cli": gitlabCli = args[i]; break;
                        case "--registry-db": registryDb = args[i]; break;
                        case "--db": db = args[i]; break;
                        case "--actor": actorName = args[i]; break;
                        case "--workspace": workspace = args[i]; break;
                        case "--mew-mew": mewMew = args[i]; break;
                        case "--fake-script": fakeScript = args[i]; break;
                        case "--fake-scenario": fakeScenario = args[i]; break;
                    }
                }
                else remaining.Add(args[i]);
            }
            if (remaining.FirstOrDefault() == "kk") remaining.RemoveAt(0);
            string[] commandNames = ["progress", "snapshot", "anchor", "doctor", "probe", "prompt", "actor", "project", "milestone", "wizard", "delegation", "rollback", "vcs", "register", "register-batch", "relation", "list", "show", "ready", "hold", "unhold", "cancel", "force-grant", "force", "transition", "spawn", "resume", "interrupt", "execution", "report", "review", "verdict", "accept", "document", "archive", "context", "handoff", "handoff-confirm", "handoff-status", "version", "--help", "-h"];
            if (remaining.Count > 0 && !commandNames.Contains(remaining[0]))
                throw new ArgumentException($"Unknown command: {remaining[0]}");
            void Emit(object value) => output.WriteLine(JsonSerializer.Serialize(value, json ? Json : new(Json) { WriteIndented = true }));
            var helpMessages = new List<string>();
            ConsoleApp.Log = message => helpMessages.Add(message);
            string? failure = null;
            ConsoleApp.LogError = message => failure = message;
            if (remaining.SequenceEqual(new[] { "version" }))
            {
                Emit(new { version = "0.1.0" });
                return 0;
            }
            // Help is available before project/actor setup.
            var help = remaining.Count == 0 || remaining.Any(a => a is "--help" or "-h");
            var projectCommand = remaining.FirstOrDefault() == "project" && remaining.ElementAtOrDefault(1) is not ("wind" or "language");
            var snapshotCommand = remaining.FirstOrDefault() == "snapshot";
            ProjectInitialization? snapshotProject = null;
            if (!help && snapshotCommand && registryDb is not null && db is null)
            {
                var selected = SnapshotExporter.SelectedProject(registryDb);
                snapshotProject = selected.Project;
                db = selected.DatastorePath;
                workspace ??= snapshotProject.Plan.LocalPath;
                mewMew ??= Path.Combine(snapshotProject.Plan.LocalPath, "MewMew");
                prefix = snapshotProject.Plan.TicketPrefix;
            }
            if (!help && !snapshotCommand && registryDb is not null)
            {
                var registryServices = new ServiceCollection();
                registryServices.AddProjectRegistrySqlite(new SqliteConnectionStringBuilder { DataSource = registryDb }.ToString());
                await using var installation = registryServices.BuildServiceProvider();
                var registry = installation.GetRequiredService<IProjectStore>();
                if (projectCommand) db = registryDb;
                else if (db is null)
                {
                    var selected = registry.List().SingleOrDefault(p => p.ProjectId == registry.SelectedId)
                        ?? throw new InvalidOperationException("Select a project with project switch first, or pass --db.");
                    db = selected.DatastorePath;
                    workspace ??= selected.LocalPath;
                    mewMew ??= Path.Combine(selected.LocalPath, "MewMew");
                    prefix = registry.Get(selected.ProjectId)!.Plan.TicketPrefix;
                }
            }
            if (!help)
            {
                // Explicit options/environment and the installation registry take precedence.
                // Discovery fills each missing path independently, starting at cwd.
                if (db is null || workspace is null || mewMew is null)
                {
                    var root = FindProjectRoot(Environment.CurrentDirectory);
                    if (root is not null)
                    {
                        db ??= Path.Combine(root, ".mewmew", "project.db");
                        workspace ??= root;
                        mewMew ??= Path.Combine(root, "MewMew");
                    }
                }
                ArgumentException.ThrowIfNullOrWhiteSpace(db, "--db or MEOWVERSE_DB");
                if (!snapshotCommand) ArgumentException.ThrowIfNullOrWhiteSpace(actorName, "--actor");
            }
            var connection = new SqliteConnectionStringBuilder { DataSource = help ? ":memory:" : db! }.ToString();
            var app = ConsoleApp.Create();
            app.UseFilter<CommandErrorFilter>();
            var snapshotCommands = new SnapshotCommands((outPath, full) =>
                new SnapshotExporter(connection, Path.GetFullPath(workspace ?? Environment.CurrentDirectory),
                    Path.GetFullPath(mewMew ?? ".mewmew", workspace ?? Environment.CurrentDirectory), snapshotProject)
                    .Export(outPath, full), value => output.WriteLine(JsonSerializer.Serialize(value, Json)));
            app.Add("snapshot", snapshotCommands.Export);
            if (!help && snapshotCommand)
            {
                if (!remaining.Contains("--out")) throw new ArgumentException("snapshot requires --out <path>.");
                await app.RunAsync(remaining.ToArray());
                if (failure is not null) throw new ArgumentException(failure);
                return Environment.ExitCode == 0 ? 0 : 1;
            }
            if (!help && remaining.FirstOrDefault() == "doctor")
            {
                if (remaining.Count != 1) throw new ArgumentException("doctor accepts only global options.");
                Emit(DiagnoseProject(connection, workspace, mewMew, actorName!));
                return 0;
            }
            if (!help && remaining.FirstOrDefault() == "anchor")
            {
                if (remaining.Count != 2 || remaining[1] is not ("init" or "checkpoint"))
                    throw new ArgumentException("Usage: anchor init|checkpoint (global --actor required).");
                var anchor = new TrustAnchorStore(connection, Path.GetFullPath(workspace ?? Environment.CurrentDirectory));
                if (remaining[1] == "init") Emit(anchor.Initialize(actorName!));
                else
                {
                    var generation = anchor.Checkpoint(actorName!);
                    var result = JsonSerializer.SerializeToNode(generation, Json)!;
                    result["projection_path"] = anchor.ProjectionPath;
                    result["projection_seq"] = generation.Seq;
                    Emit(result);
                }
                return 0;
            }
            var services = new ServiceCollection();
            services.AddTicketingSqlite(connection, prefix).AddRegistrySqlite(connection)
                .AddVerificationSqlite(connection).AddJudgmentSqlite(connection)
                .AddVcsSqlite(connection, new(gitCli, githubCli, gitlabCli));
            workspace = Path.GetFullPath(workspace ?? Environment.CurrentDirectory);
            mewMew = Path.GetFullPath(mewMew ?? ".mewmew", workspace);
            services.AddAgentDispatchSqlite(connection, new FakeCliInvocation(Path.GetFullPath(fakeScript), fakeScenario))
                .AddArchiveSqlite(connection, mewMew);
            services.AddSingleton(new WorkflowPaths(workspace, mewMew, Path.GetFullPath(help ? ":memory:" : db!) + "\n" + workspace));
            services.AddConsultSqlite(connection, workspace, mewMew);
            if (projectCommand || help)
            {
                services.AddProjectRegistrySqlite(connection);
                services.AddSingleton<IProjectWorkspace, ProjectWorkspace>();
            }
            services.AddSingleton<WorkflowCommands>();
            services.AddSingleton<TicketCommandService>();
            services.AddSingleton(new TicketingOptions(prefix));
            await using var provider = services.BuildServiceProvider();
            var commands = provider.GetRequiredService<TicketCommandService>();
            var actor = help ? default : commands.RequireActor(actorName!);
            var registryService = provider.GetRequiredService<RegistryService>();
            object ActorView(Actor registered) => new
            {
                id = registered.ActorId.Value, registered.DisplayName, kind = registered.ActorKind,
                registered.CliKind, registered.State, registered.IsBoss,
                has_authenticated_probe = registered.ProbeSnapshot is { IsAuthenticated: true, Error: null }
            };
            app.Add("actor register", ([Argument] string id, string kind, string? cli = null, string? displayName = null) =>
            {
                registryService.RequireBoss(actor);
                var actorKind = Parse<ActorKind>(kind);
                var cliKind = cli is null ? (CliKind?)null : Parse<CliKind>(cli);
                var worker = actorKind is ActorKind.Cli or ActorKind.Api;
                if (worker && cliKind is null) throw new ArgumentException("CLI and API actors require --cli <cli-kind>.");
                if (!worker && cliKind is not null) throw new ArgumentException("Only CLI and API actors may carry --cli.");
                // Match the executable selected by the existing adapter composition. Workers
                // remain disabled until a boss observes a successful persisted probe.
                var executable = cliKind switch
                {
                    CliKind.Fake => Path.GetFullPath(fakeScript),
                    CliKind.Codex => "codex",
                    CliKind.OpenCode => "opencode",
                    _ => cli
                };
                var registered = registryService.RegisterActor(new(new(id), displayName ?? id, actorKind,
                    provider.GetRequiredService<IClock>().UtcNow, cliKind, executable,
                    worker ? "probe" : null, state: worker ? ActorState.Disabled : ActorState.Active));
                Emit(ActorView(registered));
            });
            async Task ProbeActor([Argument] string id)
            {
                registryService.RequireBoss(actor);
                var target = new ActorId(id);
                var probe = await provider.GetRequiredService<ExecutionSupervisor>().ProbeActor(target);
                var registered = registryService.GetActor(target)!;
                if (probe is { IsAuthenticated: true, Error: null } && registered.State == ActorState.Disabled)
                    registryService.SetState(target, ActorState.Active);
                // ProbeResult deliberately ignores Error and IsAuthenticated in its persisted
                // contract. Surface both explicitly without changing that contract.
                Emit(new { snapshot = probe, is_authenticated = probe.IsAuthenticated, error = probe.Error });
            }
            app.Add("actor probe", ProbeActor);
            app.Add("probe", ProbeActor);
            app.Add("prompt", async ([Argument] string id) =>
            {
                var prompt = await provider.GetRequiredService<InstructionProposalService>().GeneratePromptAsync(actor, new TicketId(id));
                if (json) Emit(prompt); else output.WriteLine(prompt.Text);
            });
            app.Add("actor list", () => Emit(registryService.ListActors().Select(ActorView).ToArray()));
            var ticketing = provider.GetRequiredService<TicketingService>();
            if (!help && !projectCommand && remaining.FirstOrDefault() is not ("probe" or "prompt" or "context" or "handoff" or "handoff-confirm" or "handoff-status"))
            {
                var hub = new CentralHub();
                foreach (var node in provider.GetServices<IServiceNode>()) hub.Register(node);
                await hub.InitializeAsync();
            }
            var repository = provider.GetRequiredService<ITicketRepository>();
            Ticket Required(string id) => repository.Get(new(id)) ?? throw new ArgumentException("Ticket not found.");
            void EmitTicket(Ticket ticket)
            {
                if (json) Emit(TicketView(ticket));
                else output.WriteLine($"{ticket.Id}  {ticket.Status.ToWireName()}  {ticket.Title}");
            }
            var documents = provider.GetRequiredService<DocumentVersionStore>();
            void CaptureInstruction(TicketRegistration request)
            {
                if (request.InstructionRef is null) return;
                try { documents.Capture(request.InstructionRef, mewMew, actor, "instruction"); }
                catch (Exception ex)
                { throw new InvalidOperationException($"Instruction capture failed for ticket '{request.Key}' ({request.InstructionRef}): {ex.Message}", ex); }
            }
            var vcs = provider.GetRequiredService<VcsService>();
            var guidance = provider.GetRequiredService<GuidanceService>();
            var delegations = provider.GetRequiredService<DelegationService>();
            if (!help && remaining.FirstOrDefault() is not ("probe" or "prompt")) delegations.Reconcile();
            app.Add("delegation grant", (string operations, string reason, string? milestone = null, DateTimeOffset? expires = null) =>
                Emit(delegations.Grant(actor, workspace, milestone,
                    operations.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Parse<DelegatedOperation>).ToArray(), expires, reason)));
            app.Add("delegation list", () => Emit(delegations.ListActive()));
            app.Add("delegation revoke", ([Argument] string id) => delegations.Revoke(id, actor));
            app.Add("rollback", async ([Argument] string milestone, string target, string auth, string what, string why, string avoidance) =>
            {
                await vcs.RollbackAsync(milestone, target, actor, auth, what, why, avoidance);
                Emit(new { milestone, target, authorization_id = auth, result = "rolled_back" });
            });
            if (projectCommand || help)
            {
                var projects = provider.GetRequiredService<ProjectService>();
                async Task<object> Advance(string id)
                {
                    var run = await projects.ResumeAsync(id, actor);
                    return new { initialization = run, presentation = run.Step == ProjectInitStep.Complete ? null : projects.Present(run.Id, actor) };
                }
                app.Add("project init", async (string? plan = null, string? resume = null, bool existing = false) =>
                {
                    if ((plan is null) == (resume is null)) throw new ArgumentException("Supply exactly one of --plan or --resume.");
                    if (resume is not null) { Emit(await Advance(resume)); return; }
                    var planJson = File.ReadAllText(plan!);
                    using var document = JsonDocument.Parse(planJson);
                    ValidatePlanKeys(document.RootElement);
                    var definition = JsonSerializer.Deserialize<ProjectPlan>(planJson, Json)
                        ?? throw new ArgumentException("Project plan must be an object.");
                    var run = existing ? projects.StartExisting(definition, actor) : projects.Start(definition, actor);
                    Emit(new { initialization = run, presentation = projects.Present(run.Id, actor) });
                });
                app.Add("project resume", async ([Argument] string id) => Emit(await Advance(id)));
                app.Add("project abandon", ([Argument] string id, string reason) =>
                    Emit(new { initialization = projects.Abandon(id, actor, reason), result = "abandoned" }));
                app.Add("project show", ([Argument] string id) => Emit(projects.Get(id)));
                app.Add("project present", ([Argument] string id) => Emit(projects.Present(id, actor)));
                app.Add("project approve", ([Argument] string presentation, string result, string decision) =>
                    Emit(guidance.Complete(Guid.Parse(presentation), actor, result, decision)));
                app.Add("project list", () => Emit(new { projects = projects.List(), selected = projects.Selected?.ProjectId }));
                app.Add("project switch", ([Argument] string id) => Emit(projects.Switch(id, actor)));
            }
            app.Add("project language", ([Argument] string? code = null, bool detect = false, bool clearOverride = false) =>
            {
                var value = provider.GetRequiredService<UserLanguageService>().Command(actor, code, detect, clearOverride);
                Emit(new { language = value.Language ?? "undetermined", value.Source, value.Confidence, value.DetectedAt });
            });
            var progress = provider.GetRequiredService<ProgressService>();
            app.Add("progress", ([Argument] string id, int percent, string note) => Emit(progress.Report(new(id), actor, percent, note)));
            app.Add("project wind", ([Argument] string? value = null) =>
                Emit(new { progress_wind = value is null ? progress.Wind : progress.SetWind(value, actor) }));
            app.Add("milestone strategy", (string main = "main", string develop = "develop", string milestonePattern = "milestone/<id>", string ticketPattern = "ticket/<ticket-id>") =>
                Emit(guidance.DefineStrategy(new(main, develop, milestonePattern, ticketPattern), actor)));
            app.Add("milestone create", ([Argument] string id, string name) => Emit(guidance.Create(id, name, workspace, actor)));
            app.Add("milestone list", () => Emit(guidance.Milestones()));
            app.Add("milestone close", ([Argument] string id) => Emit(guidance.Close(id, actor)));
            app.Add("milestone note", ([Argument] string id, [Argument] string note) => Emit(guidance.UpdateProgressNote(id, note, actor)));
            app.Add("milestone assign", ([Argument] string id, string ticket) => EmitTicket(guidance.Assign(id, Required(ticket).Id, actor)));
            app.Add("milestone tickets", ([Argument] string id) => Emit(guidance.Members(id).Select(TicketView)));
            app.Add("wizard list", (bool missing = false) => Emit(guidance.Detect(missing)));
            app.Add("wizard show", ([Argument] string id) => Emit(guidance.Present(id, actor)));
            app.Add("wizard complete", ([Argument] string presentation, string result, string decision) => Emit(guidance.Complete(Guid.Parse(presentation), actor, result, decision)));
            app.Add("wizard prepare-delivery", (string reason) => Emit(guidance.PrepareDelivery(actor, reason)));
            app.Add("wizard template", (string kind) => Emit(guidance.Template(Parse<JunctureKind>(kind))));
            app.Add("wizard set-template", (string kind, string id, string version, string file) =>
                Emit(guidance.SetTemplate(new(id, Parse<JunctureKind>(kind), version, File.ReadAllText(file)), actor)));

            app.Add("vcs branch", async ([Argument] string id, string host, string branch, string baseBranch) =>
                Emit(await vcs.BranchAsync(Required(id).Id, Parse<VcsHost>(host), branch, baseBranch, actor, workspace)));
            app.Add("vcs list", ([Argument] string id) => Emit(vcs.List(Required(id).Id)));
            app.Add("vcs approve", ([Argument] string link, string operation, string reason) =>
                Emit(vcs.Grant(Guid.Parse(link), Parse<VcsOperation>(operation), actor, workspace, reason)));
            app.Add("vcs push", async ([Argument] string link, string? auth = null) =>
                Emit(await vcs.ExecuteAsync(Guid.Parse(link), VcsOperation.Push, actor, workspace, auth)));
            app.Add("vcs create", async ([Argument] string link, string title, string body = "") =>
                Emit(await vcs.ExecuteAsync(Guid.Parse(link), VcsOperation.Create, actor, workspace, title: title, body: body)));
            app.Add("vcs status", async ([Argument] string link) =>
                Emit(await vcs.ExecuteAsync(Guid.Parse(link), VcsOperation.Status, actor, workspace)));
            app.Add("vcs merge", async ([Argument] string link, string? auth = null) =>
                Emit(await vcs.ExecuteAsync(Guid.Parse(link), VcsOperation.Merge, actor, workspace, auth)));
            app.Add("context", async () => Emit(await provider.GetRequiredService<ContextService>().RegenerateAsync()));
            app.Add("context gc", (int keep = 5, double minAgeHours = 24, bool dryRun = false) =>
                Emit(provider.GetRequiredService<ContextGcService>().Prune(actor, keep, minAgeHours, dryRun)));
            app.Add("handoff", async ([Argument] string id, string output) =>
                Emit(await provider.GetRequiredService<HandoffService>().GenerateAsync(Required(id).Id, actor,
                    Path.GetFullPath(output, workspace))));
            app.Add("handoff-confirm", ([Argument] string directory, string session, string summary) =>
                Emit(provider.GetRequiredService<HandoffService>().Confirm(Path.GetFullPath(directory, workspace), actor, session, summary)));
            app.Add("handoff-status", ([Argument] string directory, string session) =>
                Emit(provider.GetRequiredService<HandoffService>().GetStatus(Path.GetFullPath(directory, workspace), actor, session)));
            app.Add("register", (string title, string kind = "implement", string? instruction = null,
                string? assignee = null, string? milestone = null, string[]? blocks = null, string[]? blockedBy = null,
                string[]? requiresInfo = null, string[]? relates = null) =>
            {
                var request = new TicketRegistration("ticket", title, Parse<TicketKind>(kind),
                    assignee is null ? null : new ActorId(assignee), instruction, milestone);
                var relations = new List<TicketRelationRequest>();
                void Add(string[]? targets, RelationKind relation) => relations.AddRange(
                    (targets ?? []).Select(target => new TicketRelationRequest("ticket", target, relation)));
                relations.AddRange((blocks ?? []).Select(target => new TicketRelationRequest(target, "ticket", RelationKind.Blocks)));
                Add(blockedBy, RelationKind.Blocks); Add(requiresInfo, RelationKind.RequiresInfo); Add(relates, RelationKind.Relates);
                var ticket = commands.Register([request], relations, actor, () => CaptureInstruction(request))[0];
                EmitTicket(ticket);
            });
            app.Add("register-batch", ([Argument] string file) =>
            {
                var batch = JsonSerializer.Deserialize<Batch>(File.ReadAllText(file), Json)
                    ?? throw new ArgumentException("Batch must be an object.");
                if (batch.Tickets is null || batch.Tickets.Length == 0 || batch.Tickets.Any(t => t is null))
                    throw new ArgumentException("Batch requires nonempty tickets.");
                if (batch.Relations?.Any(r => r is null) == true) throw new ArgumentException("Null relations are forbidden.");
                var requests = batch.Tickets.Select(t => new TicketRegistration(t.Key, t.Title, Parse<TicketKind>(t.Kind),
                    t.Assignee is null ? null : new ActorId(t.Assignee), t.InstructionRef, t.Milestone)).ToArray();
                var relations = (batch.Relations ?? []).Select(r => new TicketRelationRequest(r.From, r.To, Parse<RelationKind>(r.Kind))).ToArray();
                var tickets = commands.Register(requests, relations, actor, () =>
                {
                    foreach (var request in requests) CaptureInstruction(request);
                });
                if (json) Emit(tickets.Select(TicketView)); else foreach (var ticket in tickets) EmitTicket(ticket);
            });
            app.Add("relation add", ([Argument] string from, [Argument] string to, string kind) =>
                EmitTicket(commands.AddRelation(new(from), new(to), Parse<RelationKind>(kind.Replace("-", "_")), actor)));
            app.Add("relation remove", ([Argument] string from, [Argument] string to, string kind) =>
                EmitTicket(commands.RemoveRelation(new(from), new(to), Parse<RelationKind>(kind.Replace("-", "_")), actor)));
            app.Add("list", (string? status = null, string? assignee = null, string? milestone = null) =>
            {
                var state = status is null ? (TicketStatus?)null : Parse<TicketStatus>(status);
                var tickets = repository.GetAll().Where(t => (state is null || t.Status == state) &&
                    (assignee is null || t.Assignee?.Value == assignee) && (milestone is null || t.Milestone == milestone)).ToArray();
                if (json) Emit(tickets.Select(TicketView)); else foreach (var ticket in tickets) EmitTicket(ticket);
            });
            app.Add("show", ([Argument] string id) =>
            {
                var ticket = Required(id);
                Emit(new
                {
                    ticket = TicketView(ticket),
                    relations = repository.GetAll().SelectMany(t => t.Relations).Where(r => r.From == ticket.Id || r.To == ticket.Id),
                    sessions = provider.GetRequiredService<ISessionRepository>().GetByTicket(ticket.Id),
                    reports = provider.GetRequiredService<IReportRepository>().GetByTicket(ticket.Id).Select(r => new
                    { report = r, verifications = provider.GetRequiredService<IReportRepository>().GetResults(r.ReportId) }),
                    verdicts = provider.GetRequiredService<IVerdictLedger>().GetByTicket(ticket.Id),
                    events = provider.GetRequiredService<ITicketEventStore>().GetAll().Where(e => e.TicketId == ticket.Id),
                    vcs_links = provider.GetRequiredService<VcsService>().List(ticket.Id),
                    force_operations = provider.GetRequiredService<IForceOperationStore>().GetAll().Where(o => o.TicketId == ticket.Id)
                });
            });
            app.Add("doctor", () => Emit(DiagnoseProject(connection, workspace, mewMew, actorName!)));
            app.Add("ready", ([Argument] string id) =>
            {
                EmitTicket(Value(ticketing.Ready(new(id), actor)));
            });
            app.Add("hold", ([Argument] string id, string reason) => EmitTicket(Value(ticketing.Transition(new(id), TicketStatus.OnHold, actor, reason))));
            app.Add("unhold", ([Argument] string id) => EmitTicket(Value(ticketing.Unhold(new(id), actor, "Unhold"))));
            app.Add("transition", ([Argument] string id, string to, string reason, string? session = null) =>
                EmitTicket(commands.Transition(new(id), Parse<TicketStatus>(to), actor, reason, session)));
            app.Add("cancel", ([Argument] string id, string reason) => EmitTicket(commands.Cancel(new(id), actor, reason)));
            app.Add("force-grant", (string reason) => Emit(commands.Grant(actor, reason)));
            app.Add("force", ([Argument] string id, string to, string reason, string auth) =>
                EmitTicket(commands.Force(new(id), Parse<TicketStatus>(to), actor, auth, reason, workspace)));
            var workflow = provider.GetRequiredService<WorkflowCommands>();
            app.Add("spawn", async ([Argument] string id, string? model = null, string sandbox = "workspace-write", string? prompt = null, string? progressWind = null) =>
                Emit(await workflow.Spawn(new(id), actor, model, sandbox, prompt, progressWind)));
            app.Add("resume", async ([Argument] string id) => Emit(await workflow.Resume(new(id), actor)));
            app.Add("interrupt", async ([Argument] string id) => Emit(await workflow.Interrupt(new(id))));
            var supervisor = provider.GetRequiredService<ExecutionSupervisor>();
            app.Add("execution show", ([Argument] string id) => Emit(supervisor.GetIntent(id) ?? throw new ArgumentException("Intent not found.")));
            app.Add("execution reconcile", () => Emit(new { recoveryRequired = supervisor.ReconcileExecution() }));
            app.Add("execution resolve", ([Argument] string id, int version, string kind, string reason, string evidence,
                bool executionAbsent = false, int? exitCode = null, DateTimeOffset? processExitObservedAt = null) =>
                Emit(supervisor.ResolveExecution(id, version, actor, new(kind, reason, evidence, executionAbsent, exitCode, processExitObservedAt))));

            app.Add("execution resolve-legacy", ([Argument] string id, string kind, string reason, string evidence,
                bool executionAbsent = false, int? exitCode = null, DateTimeOffset? processExitObservedAt = null) =>
                Emit(supervisor.ResolveLegacyExecution(Guid.Parse(id), actor, new(kind, reason, evidence, executionAbsent, exitCode, processExitObservedAt))));
            app.Add("report", async ([Argument] string id, string file, string? claims = null) =>
                Emit(await workflow.Report(new(id), actor, file, claims)));
            app.Add("review", ([Argument] string id, string model = "human", string? session = null, string reason = "Stage 1 reviewed") =>
                Emit(workflow.Review(new(id), actor, model, session ?? Guid.NewGuid().ToString("D"), reason)));
            app.Add("verdict", ([Argument] string id, string result, string reason, string model, string session,
                string? reasonCode = null, string? reasonLocation = null, string? reverses = null) =>
            {
                if (result is not ("accept" or "reject" or "fail")) throw new ArgumentException("Result must be accept, reject or fail.");
                Emit(workflow.Verdict(new(id), actor, Parse<VerdictDecision>(result), reason, model, session,
                    reasonCode, reasonLocation, reverses is null ? null : Guid.Parse(reverses)));
            });
            app.Add("accept", ([Argument] string id, string reason = "Boss final acceptance", string? session = null, string? auth = null) =>
                Emit(workflow.Accept(new(id), actor, reason, session ?? Guid.NewGuid().ToString("D"), auth)));
            app.Add("document capture", ([Argument] string reference) =>
                Emit(documents.Capture(reference, mewMew, actor, "manual")));
            app.Add("document versions", ([Argument] string reference) => Emit(documents.Versions(reference)));
            var documentCommands = new DocumentCommands(documents, workspace, Emit);
            app.Add("document restore", documentCommands.Restore);
            app.Add("archive restore", ([Argument] string id) => Emit(workflow.RestoreArchive(Guid.Parse(id), actor)));
            app.Add("archive preserve", ([Argument] string id) => Emit(workflow.PreserveArchive(Guid.Parse(id), actor)));
            app.Add("archive", ([Argument] string id, string action, string[] files) => Emit(workflow.Archive(new(id), action, files)));
            // ConsoleAppFramework arrays use JSON/comma syntax; archive additionally accepts space-separated files.
            if (remaining.FirstOrDefault() == "archive" && remaining.IndexOf("--files") is var filesIndex && filesIndex >= 0)
            {
                var end = filesIndex + 1;
                while (end < remaining.Count && !remaining[end].StartsWith("--")) end++;
                if (end - filesIndex > 2)
                {
                    var values = remaining.GetRange(filesIndex + 1, end - filesIndex - 1);
                    remaining.RemoveRange(filesIndex + 1, values.Count);
                    remaining.Insert(filesIndex + 1, JsonSerializer.Serialize(values));
                }
            }
            await app.RunAsync(remaining.ToArray());
            if (failure is not null) throw new ArgumentException(failure);
            if (helpMessages.Count > 0)
            {
                var text = string.Join(Environment.NewLine, helpMessages) + Environment.NewLine +
                    "Register --blocks <id[]>: This ticket blocks the specified tickets (stored as each specified ticket -> this ticket).\n" +
                    "Register --blocked-by <id[]>: This ticket is blocked by the specified tickets (stored as this ticket -> each specified ticket).\n" +
                    "Relations: relation add|remove <from> <to> --kind blocks|requires-info|relates; for blocks, from is blocked by to; requires-info and relates retain the from -> to direction.\n" +
                    "Anchor: anchor init|checkpoint --actor <registered-actor>; stores local checkpoints in <workspace>/.mewmew-anchor.\nContext: context (regenerate); context gc [--keep 5] [--min-age-hours 24] [--dry-run] (explicit generation cleanup).\nGlobal options: --registry-db <installed-app-db> (or MEOWVERSE_REGISTRY_DB; routes commands to selected project), --db <path> (or MEOWVERSE_DB), --actor <actor-id>, --json\nWorkflow options: --workspace <dir> (or MEOWVERSE_WORKSPACE; fallback cwd), --mew-mew <dir> (or MEOWVERSE_MEW_MEW; fallback .mewmew under workspace), --fake-script <path>, --fake-scenario <name>\nProject discovery: missing paths use the nearest ancestor (including cwd) containing a .mewmew directory, up to the filesystem root: DB .mewmew/project.db, workspace project root, MewMew MewMew/ under root. Explicit paths and the installation registry take precedence.\nProject: project init --plan <json> [--existing] | --resume <id>; project approve <presentation> --result <text> --decision approve; project show|present|resume <id>; project list; project switch <id>. project language [<code>|--detect|--clear-override] uses the selected project DB and accepts any active registered non-system actor. Other project commands use the installation DB (--registry-db or --db). Use --existing to initialize an existing checkout while preserving its history and origin.\nDelegation: delegation grant --operations acceptance,force,push,merge,rollback --reason <text> [--milestone <id>] [--expires <datetime>]; delegation list; delegation revoke <id>; force/accept/vcs push/vcs merge --auth <delegation-id>. Money operations are excluded. Rollback: check out the milestone branch with a clean tree, then rollback <milestone> --target <ancestor> --auth <id> --what <failure> --why <cause> --avoidance <prevention>. Requires rollback and force scopes, records high importance memory before Git, restores the milestone tree in a new commit and compensates tickets to ready. Failed or pending rollback requires inspection of Git and event history before retry.\nVCS options: --git-cli <path>, --github-cli <path>, --gitlab-cli <path>; vcs branch <ticket> --host github|gitlab --branch <name> --base-branch <name>; vcs approve <link> --operation push|merge --reason <text>; vcs push|merge <link> --auth <id>; vcs create <link> --title <text> [--body <text>]; vcs status <link>; vcs list <ticket>";
                if (json) Emit(new { help = text }); else output.WriteLine(text);
            }
            return Environment.ExitCode;
        }
        catch (Exception ex)
        {
            var mapped = ErrorMapper.FromException(capture.Exception ?? ex);
            if (json) output.WriteLine(JsonSerializer.Serialize(mapped, Json));
            else error.WriteLine(mapped == ErrorMapper.UnexpectedError ? mapped.Message : ex.Message);
            return 1;
        }
        finally
        {
            CommandErrorFilter.Current.Value = null;
            ConsoleApp.Log = oldLog;
            ConsoleApp.LogError = oldError;
            Environment.ExitCode = oldExitCode;
        }
    }

    private static IReadOnlyList<MeOwVERsE.KittenKitten.Doctor.Domain.Diagnostic> DiagnoseProject(
        string connection, string? workspace, string? mewMew, string actorName)
    {
        // No migrations, hub initialization, context generation or delegation reconciliation.
        using var database = new SqliteTicketingDatabase(connection, readOnly: true);
        using (var check = new SqliteConnection(new SqliteConnectionStringBuilder(connection) { Mode = SqliteOpenMode.ReadOnly }.ToString()))
        {
            check.Open();
            using var command = check.CreateCommand();
            command.CommandText = "SELECT 1 FROM actors WHERE actor_id=$actor AND state='active' AND actor_kind<>'system'";
            command.Parameters.AddWithValue("$actor", actorName!);
            if (command.ExecuteScalar() is null) throw new UnauthorizedAccessException("An active registered actor is required.");
        }
        var doctorWorkspace = Path.GetFullPath(workspace ?? Environment.CurrentDirectory);
        var doctorMewMew = Path.GetFullPath(mewMew ?? ".mewmew", doctorWorkspace);
        var eventStore = new SqliteTicketEventStore(database);
        var doctor = new MeOwVERsE.KittenKitten.Doctor.Application.DoctorService(
            new MeOwVERsE.KittenKitten.Doctor.Infrastructure.SqliteDoctorSource(connection, doctorWorkspace, doctorMewMew),
            new SqliteManualOperationStore(database, eventStore), eventStore, new MeOwVERsE.Common.Infrastructure.SystemClock());
        return doctor.Diagnose();
    }

    private static string? FindProjectRoot(string currentDirectory)
    {
        for (var directory = new DirectoryInfo(currentDirectory); directory is not null; directory = directory.Parent)
            if (Directory.Exists(Path.Combine(directory.FullName, ".mewmew"))) return directory.FullName;
        return null;
    }

    private static T Parse<T>(string name) where T : struct, Enum
    {
        foreach (var value in Enum.GetValues<T>())
            if (string.Equals(JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()), name, StringComparison.OrdinalIgnoreCase)) return value;
        throw new ArgumentException($"Unknown {typeof(T).Name}: {name}");
    }

    private static object TicketView(Ticket t) => new
    {
        id = t.Id.Value, t.Title, t.Kind, t.Status, t.PreviousStatus, assignee = t.Assignee?.Value,
        t.InstructionRef, t.Milestone, t.BaselineJson, t.CreatedAt, t.UpdatedAt
    };

    public sealed record Batch(BatchTicket[] Tickets, BatchRelation[]? Relations = null);
    public sealed record BatchTicket(string Key, string Title, string Kind = "implement", string? Assignee = null,
        string? InstructionRef = null, string? Milestone = null);
    public sealed record BatchRelation(string From, string To, string Kind);
}
