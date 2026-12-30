using System.Reflection;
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
using MeOwVERsE.KittenKitten.Archive.Domain;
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
using MeOwVERsE.KittenKitten.Tower.Application;
using MeOwVERsE.KittenKitten.Tower.Domain;
using MeOwVERsE.KittenKitten.Tower.Infrastructure;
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
            string? projectId = null;
            string prefix = "KKT-";
            string gitCli = "git", githubCli = "gh", gitlabCli = "glab";
            string fakeScript = Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh"), fakeScenario = "success";
            string? towerUrl = Environment.GetEnvironmentVariable("MEOWVERSE_TOWER_URL");
            string towerRepository = Environment.GetEnvironmentVariable("MEOWVERSE_TOWER_REPOSITORY") ?? "cscp";
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] == "--json") continue;
                if (args[i] is "--project" or "--registry-db" or "--db" or "--actor" or "--workspace" or "--mew-mew" or "--fake-script" or "--fake-scenario" or "--git-cli" or "--github-cli" or "--gitlab-cli" or "--tower-url" or "--tower-repository")
                {
                    var option = args[i];
                    if (++i == args.Length || args[i].StartsWith("--")) throw new ArgumentException($"{option} requires a value.");
                    switch (option)
                    {
                        case "--git-cli": gitCli = args[i]; break;
                        case "--github-cli": githubCli = args[i]; break;
                        case "--gitlab-cli": gitlabCli = args[i]; break;
                        case "--project": projectId = args[i]; break;
                        case "--registry-db": registryDb = args[i]; break;
                        case "--db": db = args[i]; break;
                        case "--actor": actorName = args[i]; break;
                        case "--workspace": workspace = args[i]; break;
                        case "--mew-mew": mewMew = args[i]; break;
                        case "--fake-script": fakeScript = args[i]; break;
                        case "--fake-scenario": fakeScenario = args[i]; break;
                        case "--tower-url": towerUrl = args[i]; break;
                        case "--tower-repository": towerRepository = args[i]; break;
                    }
                }
                else remaining.Add(args[i]);
            }
            if (remaining.FirstOrDefault() == "kk") remaining.RemoveAt(0);
            string[] commandNames = ["progress", "snapshot", "anchor", "doctor", "probe", "prompt", "actor", "participant", "project", "milestone", "wizard", "delegation", "rollback", "vcs", "ref", "issue", "register", "register-batch", "relation", "assign", "list", "show", "ready", "hold", "unhold", "cancel", "force-grant", "force", "transition", "spawn", "resume", "interrupt", "execution", "report", "review", "verdict", "correct", "accept", "document", "archive", "context", "handoff", "handoff-confirm", "handoff-status", "tower", "version", "--help", "-h"];
            if (remaining.Count > 0 && !commandNames.Contains(remaining[0]))
                throw new ArgumentException($"Unknown command: {remaining[0]}");
            void Emit(object value) => output.WriteLine(JsonSerializer.Serialize(value, json ? Json : new(Json) { WriteIndented = true }));
            var helpMessages = new List<string>();
            ConsoleApp.Log = message => helpMessages.Add(message);
            string? failure = null;
            ConsoleApp.LogError = message => failure = message;
            if (remaining.SequenceEqual(new[] { "version" }))
            {
                var informational = typeof(Program).Assembly
                    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
                Emit(new { version = informational.Split('+')[0] });
                return 0;
            }
            // Help is available before project/actor setup.
            var help = remaining.Count == 0 || remaining.Any(a => a is "--help" or "-h");
            var projectCommand = remaining.FirstOrDefault() == "project" && remaining.ElementAtOrDefault(1) is not ("wind" or "language" or "outbox");
            var snapshotCommand = remaining.FirstOrDefault() == "snapshot";
            ProjectInitialization? snapshotProject = null;
            if (!help && db is null)
            {
                var marker = projectCommand ? null : ProjectRootIdentity.Discover(Environment.CurrentDirectory);
                var effectiveRegistry = registryDb ?? DefaultRegistryPath();
                if (registryDb is null && (projectCommand || projectId is not null || File.Exists(effectiveRegistry)))
                    registryDb = effectiveRegistry;
                if (projectCommand && registryDb is not null)
                {
                    db = registryDb;
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(db))!);
                }
                else if (marker is not null)
                {
                    workspace ??= marker.Value.Root;
                    mewMew ??= Path.Combine(marker.Value.Root, "MewMew");
                    if (registryDb is not null)
                    {
                        var registered = ResolveRegisteredProject(registryDb, marker.Value.ProjectId);
                        snapshotProject = registered.Project;
                        db = registered.DatastorePath;
                        prefix = registered.Project.Plan.TicketPrefix;
                    }
                    else
                    {
                        var legacyRoot = Directory.Exists(Path.Combine(marker.Value.Root, ".mewmew"))
                            ? marker.Value.Root : FindProjectRoot(Environment.CurrentDirectory);
                        if (legacyRoot is not null) db = Path.Combine(legacyRoot, ".mewmew", "project.db");
                    }
                }
                else if (projectId is not null)
                {
                    var registered = ResolveRegisteredProject(registryDb!, projectId);
                    snapshotProject = registered.Project;
                    db = registered.DatastorePath;
                    workspace ??= registered.Project.Plan.LocalPath;
                    mewMew ??= Path.Combine(registered.Project.Plan.LocalPath, "MewMew");
                    prefix = registered.Project.Plan.TicketPrefix;
                }
                else if (registryDb is not null)
                    throw new ArgumentException("No project root marker (.meowverse/project.json) was found. Run inside a project root, pass --db, or pass --project <id>.");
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
            // These commands deliberately avoid ordinary startup, but still share binding.
            TrustAnchorStore Anchor() => new(connection, Path.GetFullPath(workspace ?? Environment.CurrentDirectory));
            app.Add("anchor init", () => Emit(Anchor().Initialize(actorName!)));
            app.Add("anchor checkpoint", () =>
            {
                var anchor = Anchor();
                var generation = anchor.Checkpoint(actorName!);
                var result = JsonSerializer.SerializeToNode(generation, Json)!;
                result["projection_path"] = anchor.ProjectionPath;
                result["projection_seq"] = generation.Seq;
                Emit(result);
            });
            var services = new ServiceCollection();
            services.AddTicketingSqlite(connection, prefix).AddRegistrySqlite(connection)
                .AddVerificationSqlite(connection).AddJudgmentSqlite(connection)
                .AddVcsSqlite(connection, new(gitCli, githubCli, gitlabCli));
            workspace = Path.GetFullPath(workspace ?? Environment.CurrentDirectory);
            mewMew = Path.GetFullPath(mewMew ?? ".mewmew", workspace);
            services.AddAgentDispatchSqlite(connection, new FakeCliInvocation(Path.GetFullPath(fakeScript), fakeScenario))
                .AddArchiveSqlite(connection, mewMew);
            // The client state of the tower is a store of its own under the MewMew folder, so the kk
            // schema stays untouched.
            services.AddTowerClient(mewMew);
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
            var actor = help ? default : new ActorId(actorName!);
            // Resolve services and run startup only once the dispatcher has bound the command.
            var startup = new Lazy<Task>(async () =>
            {
                if (help) return;
                provider.GetRequiredService<TicketCommandService>().RequireActor(actorName!);
                if (!projectCommand && remaining.FirstOrDefault() is not ("probe" or "prompt" or "context" or "handoff" or "handoff-confirm" or "handoff-status"))
                {
                    var hub = new CentralHub();
                    foreach (var node in provider.GetServices<IServiceNode>()) hub.Register(node);
                    await hub.InitializeAsync();
                }
                if (remaining.FirstOrDefault() is not ("probe" or "prompt"))
                    provider.GetRequiredService<DelegationService>().Reconcile();
            });
            T Resolve<T>() where T : notnull
            {
                startup.Value.GetAwaiter().GetResult();
                return provider.GetRequiredService<T>();
            }
            Lazy<T> Deferred<T>() where T : notnull => new(Resolve<T>);
            var commands = Deferred<TicketCommandService>();
            var registryService = Deferred<RegistryService>();
            object ActorView(Actor registered) => new
            {
                id = registered.ActorId.Value, registered.DisplayName, kind = registered.ActorKind,
                registered.CliKind, registered.State, registered.IsBoss,
                has_authenticated_probe = registered.ProbeSnapshot is { IsAuthenticated: true, Error: null }
            };
            app.Add("actor register", ([Argument] string id, string kind, string? cli = null, string? displayName = null) =>
            {
                registryService.Value.RequireBoss(actor);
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
                    CliKind.Antigravity => "agy",
                    CliKind.OpenCode => "opencode",
                    _ => cli
                };
                var registered = registryService.Value.RegisterActor(new(new(id), displayName ?? id, actorKind,
                    Resolve<IClock>().UtcNow, cliKind, executable,
                    worker ? "probe" : null, state: worker ? ActorState.Disabled : ActorState.Active));
                Emit(ActorView(registered));
            });
            async Task ProbeActor([Argument] string id)
            {
                registryService.Value.RequireBoss(actor);
                var target = new ActorId(id);
                var probe = await Resolve<ExecutionSupervisor>().ProbeActor(target);
                var registered = registryService.Value.GetActor(target)!;
                if (probe is { IsAuthenticated: true, Error: null } && registered.State == ActorState.Disabled)
                    registryService.Value.SetState(target, ActorState.Active);
                // ProbeResult deliberately ignores Error and IsAuthenticated in its persisted
                // contract. Surface both explicitly without changing that contract.
                Emit(new { snapshot = probe, is_authenticated = probe.IsAuthenticated, error = probe.Error });
            }
            app.Add("actor probe", ProbeActor);
            app.Add("probe", ProbeActor);
            app.Add("prompt", async ([Argument] string id) =>
            {
                var prompt = await Resolve<InstructionProposalService>().GeneratePromptAsync(actor, new TicketId(id));
                if (json) Emit(prompt); else output.WriteLine(prompt.Text);
            });
            app.Add("actor list", () => Emit(registryService.Value.ListActors().Select(ActorView).ToArray()));
            var participants = Deferred<IParticipantRepository>();
            object ParticipantView(Participant registered) => new
            {
                id = registered.ParticipantId.Value, registered.DisplayName, registered.Affiliation,
                kind = ParticipantKinds.Token(registered.Kind), registered.Notes,
                registered.CreatedAt, registered.UpdatedAt
            };
            Participant RequiredParticipant(string id) => participants.Value.Get(new(id)) ??
                throw new ArgumentException($"Participant '{id}' is not registered.");
            app.Add("participant register", ([Argument] string id, string name, string kind,
                string? affiliation = null, string? notes = null) =>
            {
                var participantKind = ParticipantKinds.Parse(kind);
                var now = Resolve<IClock>().UtcNow;
                // Register-if-absent: an existing id keeps the stored participant unchanged.
                var registered = participants.Value.Register(new(new(id), name, participantKind, now,
                    affiliation, notes));
                Emit(ParticipantView(registered));
            });
            app.Add("participant list", () => Emit(participants.Value.GetAll().Select(ParticipantView).ToArray()));
            app.Add("participant show", ([Argument] string id) =>
            {
                var participant = RequiredParticipant(id);
                Emit(new
                {
                    participant = ParticipantView(participant),
                    actors = participants.Value.GetActors(participant.ParticipantId).Select(a => a.Value).ToArray()
                });
            });
            app.Add("participant bind", ([Argument] string id, string actorId) =>
            {
                var participant = RequiredParticipant(id);
                participants.Value.BindActor(participant.ParticipantId, new(actorId));
                Emit(new
                {
                    participant = ParticipantView(participant),
                    actors = participants.Value.GetActors(participant.ParticipantId).Select(a => a.Value).ToArray()
                });
            });
            app.Add("participant unbind", ([Argument] string id, string actorId) =>
            {
                var participant = RequiredParticipant(id);
                participants.Value.UnbindActor(participant.ParticipantId, new(actorId));
                Emit(new
                {
                    participant = ParticipantView(participant),
                    actors = participants.Value.GetActors(participant.ParticipantId).Select(a => a.Value).ToArray()
                });
            });
            var ticketing = Deferred<TicketingService>();
            var repository = Deferred<ITicketRepository>();
            Ticket Required(string id) => repository.Value.Get(new(id)) ?? throw new ArgumentException("Ticket not found.");
            void EmitTicket(Ticket ticket)
            {
                if (json) Emit(TicketView(ticket));
                else output.WriteLine($"{ticket.Id}  {ticket.Status.ToWireName()}  {ticket.Title}");
            }
            var documents = Deferred<DocumentVersionStore>();
            void CaptureInstruction(TicketRegistration request)
            {
                if (request.InstructionRef is null) return;
                try { documents.Value.Capture(request.InstructionRef, mewMew, actor, "instruction"); }
                catch (Exception ex)
                { throw new InvalidOperationException($"Instruction capture failed for ticket '{request.Key}' ({request.InstructionRef}): {ex.Message}", ex); }
            }
            var vcs = Deferred<VcsService>();
            var guidance = Deferred<GuidanceService>();
            var delegations = Deferred<DelegationService>();
            app.Add("delegation grant", (string operations, string reason, string? milestone = null, DateTimeOffset? expires = null) =>
                Emit(delegations.Value.Grant(actor, workspace, milestone,
                    operations.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Parse<DelegatedOperation>).ToArray(), expires, reason)));
            app.Add("delegation list", () => Emit(delegations.Value.ListActive()));
            app.Add("delegation revoke", ([Argument] string id) => delegations.Value.Revoke(id, actor));
            app.Add("rollback", async ([Argument] string milestone, string target, string auth, string what, string why, string avoidance) =>
            {
                await vcs.Value.RollbackAsync(milestone, target, actor, auth, what, why, avoidance);
                Emit(new { milestone, target, authorization_id = auth, result = "rolled_back" });
            });
            if (projectCommand || help)
            {
                var projects = Deferred<ProjectService>();
                async Task<object> Advance(string id)
                {
                    var run = await projects.Value.ResumeAsync(id, actor);
                    if (run.Step == ProjectInitStep.Complete) ProjectRootIdentity.Write(run.Plan.LocalPath, run.Id);
                    return new { initialization = run, presentation = run.Step == ProjectInitStep.Complete ? null : projects.Value.Present(run.Id, actor) };
                }
                app.Add("project init", async (string? plan = null, string? resume = null, bool existing = false) =>
                {
                    var projectService = projects.Value;
                    if ((plan is null) == (resume is null)) throw new ArgumentException("Supply exactly one of --plan or --resume.");
                    if (resume is not null) { Emit(await Advance(resume)); return; }
                    var planJson = File.ReadAllText(plan!);
                    using var document = JsonDocument.Parse(planJson);
                    ValidatePlanKeys(document.RootElement);
                    var definition = JsonSerializer.Deserialize<ProjectPlan>(planJson, Json)
                        ?? throw new ArgumentException("Project plan must be an object.");
                    var run = existing ? projectService.StartExisting(definition, actor) : projectService.Start(definition, actor);
                    Emit(new { initialization = run, presentation = projects.Value.Present(run.Id, actor) });
                });
                app.Add("project resume", async ([Argument] string id) => Emit(await Advance(id)));
                app.Add("project abandon", ([Argument] string id, string reason) =>
                    Emit(new { initialization = projects.Value.Abandon(id, actor, reason), result = "abandoned" }));
                app.Add("project show", ([Argument] string id) => Emit(projects.Value.Get(id)));
                app.Add("project present", ([Argument] string id) => Emit(projects.Value.Present(id, actor)));
                app.Add("project approve", ([Argument] string presentation, string result, string decision) =>
                    Emit(guidance.Value.Complete(Guid.Parse(presentation), actor, result, decision)));
                app.Add("project list", () => Emit(new { projects = projects.Value.List(), selected = projects.Value.Selected?.ProjectId }));
                app.Add("project mark", (string projectId, string? root = null, bool force = false) =>
                {
                    var registered = projects.Value.List().SingleOrDefault(p => p.ProjectId == projectId)
                        ?? throw new ArgumentException($"Unknown registered project id '{projectId}'.");
                    var path = ProjectRootIdentity.Write(root ?? Environment.CurrentDirectory, registered.ProjectId, force);
                    Emit(new { path, project_id = registered.ProjectId });
                });
                app.Add("project switch", ([Argument] string id) => Emit(projects.Value.Switch(id, actor)));
            }
            app.Add("project language", ([Argument] string? code = null, bool detect = false, bool clearOverride = false) =>
            {
                var value = Resolve<UserLanguageService>().Command(actor, code, detect, clearOverride);
                Emit(new { language = value.Language ?? "undetermined", value.Source, value.Confidence, value.DetectedAt });
            });
            var outbox = new SnapshotOutbox(connection, workspace, mewMew, snapshotProject);
            var initialOutboxExport = false;
            app.Add("project outbox", ([Argument] string? path = null) =>
            {
                // Showing accepts any active registered non-system actor, like wind/language.
                Resolve<IGuidanceStore>().RequireActor(actor);
                if (path is not null)
                {
                    registryService.Value.RequireBoss(actor);
                    outbox.Set(path);
                    initialOutboxExport = path != "off";
                }
                Emit(new { snapshot_outbox = outbox.PathSetting() ?? "not set" });
            });
            var progress = Deferred<ProgressService>();
            app.Add("progress", ([Argument] string id, int percent, string note) => Emit(progress.Value.Report(new(id), actor, percent, note)));
            app.Add("project wind", ([Argument] string? value = null) =>
                Emit(new { progress_wind = value is null ? progress.Value.Wind : progress.Value.SetWind(value, actor) }));
            app.Add("milestone strategy", (string main = "main", string develop = "develop", string milestonePattern = "milestone/<id>", string ticketPattern = "ticket/<ticket-id>") =>
                Emit(guidance.Value.DefineStrategy(new(main, develop, milestonePattern, ticketPattern), actor)));
            app.Add("milestone create", ([Argument] string id, string name) => Emit(guidance.Value.Create(id, name, workspace, actor)));
            app.Add("milestone list", () => Emit(guidance.Value.Milestones()));
            app.Add("milestone close", ([Argument] string id) => Emit(guidance.Value.Close(id, actor)));
            app.Add("milestone note", ([Argument] string id, [Argument] string note) => Emit(guidance.Value.UpdateProgressNote(id, note, actor)));
            app.Add("milestone assign", ([Argument] string id, string ticket) => EmitTicket(guidance.Value.Assign(id, Required(ticket).Id, actor)));
            app.Add("milestone tickets", ([Argument] string id) => Emit(guidance.Value.Members(id).Select(TicketView)));
            app.Add("wizard list", (bool missing = false) => Emit(guidance.Value.Detect(missing)));
            app.Add("wizard show", ([Argument] string id) => Emit(guidance.Value.Present(id, actor)));
            app.Add("wizard complete", ([Argument] string presentation, string result, string decision) => Emit(guidance.Value.Complete(Guid.Parse(presentation), actor, result, decision)));
            app.Add("wizard prepare-delivery", (string reason) => Emit(guidance.Value.PrepareDelivery(actor, reason)));
            app.Add("wizard template", (string kind) => Emit(guidance.Value.Template(Parse<JunctureKind>(kind))));
            app.Add("wizard set-template", (string kind, string id, string version, string file) =>
                Emit(guidance.Value.SetTemplate(new(id, Parse<JunctureKind>(kind), version, File.ReadAllText(file)), actor)));

            app.Add("vcs branch", async ([Argument] string id, string host, string branch, string baseBranch) =>
                Emit(await vcs.Value.BranchAsync(Required(id).Id, Parse<VcsHost>(host), branch, baseBranch, actor, workspace)));
            app.Add("vcs list", ([Argument] string id) => Emit(vcs.Value.List(Required(id).Id)));
            app.Add("vcs approve", ([Argument] string link, string operation, string reason) =>
                Emit(vcs.Value.Grant(Guid.Parse(link), Parse<VcsOperation>(operation), actor, workspace, reason)));
            app.Add("vcs push", async ([Argument] string link, string? auth = null) =>
                Emit(await vcs.Value.ExecuteAsync(Guid.Parse(link), VcsOperation.Push, actor, workspace, auth)));
            app.Add("vcs create", async ([Argument] string link, string title, string body = "") =>
                Emit(await vcs.Value.ExecuteAsync(Guid.Parse(link), VcsOperation.Create, actor, workspace, title: title, body: body)));
            app.Add("vcs status", async ([Argument] string link) =>
                Emit(await vcs.Value.ExecuteAsync(Guid.Parse(link), VcsOperation.Status, actor, workspace)));
            app.Add("vcs merge", async ([Argument] string link, string? auth = null) =>
                Emit(await vcs.Value.ExecuteAsync(Guid.Parse(link), VcsOperation.Merge, actor, workspace, auth)));

            // The client of a tower: the node side of the push and the pull (spec chapter 7).
            // The client state (the watermark, the entries held for sending and the refusals of
            // the tower) lives in a store of its own under the MewMew folder, so the kk schema
            // stays untouched.
            var towerClient = Deferred<TowerClientService>();
            var towerReplica = Deferred<ITowerClientStore>();
            object TowerState()
            {
                var state = towerClient.Value.State(towerRepository);
                return new
                {
                    repository = state.Repository,
                    watermark = state.Watermark,
                    held = state.Held.Select(held => new
                    {
                        id = held.Id, held.Kind, held.TicketId, held.Sha256, held.CreatedAt
                    }).ToArray(),
                    rejections = state.Rejections.Select(rejection => new
                    {
                        id = rejection.Id, rejection.Reason, rejection.Detail, rejection.RejectedAt
                    }).ToArray(),
                    replica = towerReplica.Value.Replica(towerRepository).Select(entry => new
                    {
                        id = entry.Id, entry.Watermark, entry.Kind, entry.TicketId, entry.Sha256
                    }).ToArray()
                };
            }
            TowerConnection Tower() => new(
                towerUrl ?? throw new ArgumentException("--tower-url or MEOWVERSE_TOWER_URL is required."),
                towerRepository,
                TowerClientService.ReadToken());
            app.Add("tower push", async () =>
            {
                var outcomes = await towerClient.Value.PushAsync(Tower());
                Emit(new
                {
                    repository = towerRepository,
                    results = outcomes.Select(outcome => new
                    {
                        id = outcome.Id, outcome.Status, outcome.Watermark, outcome.Reason, outcome.Detail
                    }).ToArray(),
                    state = TowerState()
                });
            });
            app.Add("tower pull", async () =>
            {
                var applied = await towerClient.Value.PullAsync(Tower(), (entry, _) =>
                {
                    // The local replica of a node keeps the entries the tower holds. The replica is
                    // the sidecar store itself: an applied entry is remembered there, so that the
                    // node can show what it has taken.
                    towerReplica.Value.Apply(towerRepository, entry);
                    return Task.CompletedTask;
                });
                Emit(new
                {
                    repository = towerRepository,
                    applied = applied.Select(entry => new { entry.Id, entry.Kind, entry.Watermark }).ToArray(),
                    state = TowerState()
                });
            });
            app.Add("tower hold", ([Argument] string kind, string payload, string? ticketId = null) =>
            {
                // Holds an entry for sending without pushing it. The payload is a JSON object.
                using var document = JsonDocument.Parse(payload);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new ArgumentException("The payload of an entry must be a JSON object.");
                var entry = towerClient.Value.Create(towerRepository, kind, document.RootElement, ticketId,
                    actorName);
                Emit(new { entry = new { entry.Id, entry.Kind, entry.TicketId, entry.Sha256 }, state = TowerState() });
            });
            app.Add("tower state", () => Emit(TowerState()));
            app.Add("context", async () => Emit(await Resolve<ContextService>().RegenerateAsync()));
            app.Add("context gc", (int keep = 5, double minAgeHours = 24, bool dryRun = false) =>
                Emit(Resolve<ContextGcService>().Prune(actor, keep, minAgeHours, dryRun)));
            app.Add("handoff", async ([Argument] string id, string output) =>
                Emit(await Resolve<HandoffService>().GenerateAsync(Required(id).Id, actor,
                    Path.GetFullPath(output, workspace))));
            app.Add("handoff-confirm", ([Argument] string directory, string session, string summary) =>
                Emit(Resolve<HandoffService>().Confirm(Path.GetFullPath(directory, workspace), actor, session, summary)));
            app.Add("handoff-status", ([Argument] string directory, string session) =>
                Emit(Resolve<HandoffService>().GetStatus(Path.GetFullPath(directory, workspace), actor, session)));
            app.Add("register", (string title, string kind = "implement", string? instruction = null,
                string? assignee = null, string? milestone = null, string[]? blocks = null, string[]? blockedBy = null,
                string[]? requiresInfo = null, string[]? relates = null, string? implementer = null, string? auditor = null) =>
            {
                var request = new TicketRegistration("ticket", title, Parse<TicketKind>(kind),
                    assignee is null ? null : new ActorId(assignee), instruction, milestone,
                    implementer is null ? null : new ParticipantId(implementer),
                    auditor is null ? null : new ParticipantId(auditor));
                var relations = new List<TicketRelationRequest>();
                void Add(string[]? targets, RelationKind relation) => relations.AddRange(
                    (targets ?? []).Select(target => new TicketRelationRequest("ticket", target, relation)));
                relations.AddRange((blocks ?? []).Select(target => new TicketRelationRequest(target, "ticket", RelationKind.Blocks)));
                Add(blockedBy, RelationKind.Blocks); Add(requiresInfo, RelationKind.RequiresInfo); Add(relates, RelationKind.Relates);
                var ticket = commands.Value.Register([request], relations, actor, () => CaptureInstruction(request))[0];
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
                var tickets = commands.Value.Register(requests, relations, actor, () =>
                {
                    foreach (var request in requests) CaptureInstruction(request);
                });
                if (json) Emit(tickets.Select(TicketView)); else foreach (var ticket in tickets) EmitTicket(ticket);
            });
            app.Add("assign", ([Argument] string id, string? implementer = null, string? auditor = null,
                bool clearImplementer = false, bool clearAuditor = false) =>
            {
                var ticket = Required(id);
                if (implementer is null && auditor is null && !clearImplementer && !clearAuditor)
                    throw new ArgumentException("Supply --implementer, --auditor, --clear-implementer or --clear-auditor.");
                // Unnamed slots keep their current value; only the named slots change.
                var nextImplementer = clearImplementer ? null
                    : implementer is null ? ticket.ImplementerParticipant : new ParticipantId(implementer);
                var nextAuditor = clearAuditor ? null
                    : auditor is null ? ticket.AuditorParticipant : new ParticipantId(auditor);
                EmitTicket(commands.Value.AssignParticipants(ticket.Id, nextImplementer, nextAuditor, actor));
            });
            app.Add("relation add", ([Argument] string from, [Argument] string to, string kind) =>
                EmitTicket(commands.Value.AddRelation(new(from), new(to), Parse<RelationKind>(kind.Replace("-", "_")), actor)));
            app.Add("relation remove", ([Argument] string from, [Argument] string to, string kind) =>
                EmitTicket(commands.Value.RemoveRelation(new(from), new(to), Parse<RelationKind>(kind.Replace("-", "_")), actor)));
            app.Add("list", (string? status = null, string? assignee = null, string? milestone = null) =>
            {
                var state = status is null ? (TicketStatus?)null : Parse<TicketStatus>(status);
                var tickets = repository.Value.GetAll().Where(t => (state is null || t.Status == state) &&
                    (assignee is null || t.Assignee?.Value == assignee) && (milestone is null || t.Milestone == milestone)).ToArray();
                if (json) Emit(tickets.Select(TicketView)); else foreach (var ticket in tickets) EmitTicket(ticket);
            });
            app.Add("show", ([Argument] string id) =>
            {
                var ticket = Required(id);
                Emit(new
                {
                    ticket = TicketView(ticket),
                    relations = repository.Value.GetAll().SelectMany(t => t.Relations).Where(r => r.From == ticket.Id || r.To == ticket.Id),
                    sessions = Resolve<ISessionRepository>().GetByTicket(ticket.Id),
                    reports = Resolve<IReportRepository>().GetByTicket(ticket.Id).Select(r => new
                    { report = r, verifications = Resolve<IReportRepository>().GetResults(r.ReportId) }),
                    verdicts = Resolve<IVerdictLedger>().GetByTicket(ticket.Id),
                    // The instruction written with a rejection: its state tells the operator
                    // whether a correction is still waiting for the next execution.
                    verdict_prompts = Resolve<ICorrectionStore>().GetByTicket(ticket.Id).Select(p => new
                    {
                        verdict_id = (p.VerdictId ?? p.CorrectionId).ToString("D"),
                        state = Correction.Token(p.State),
                        delivered_session_id = p.DeliveredSessionId,
                        prompt = p.Prompt
                    }),
                    corrections = CorrectionCounts(Resolve<ICorrectionStore>(), ticket.Id),
                    events = Resolve<ITicketEventStore>().GetAll().Where(e => e.TicketId == ticket.Id),
                    vcs_links = Resolve<VcsService>().List(ticket.Id),
                    external_refs = Resolve<IExternalRefStore>().GetByTicket(ticket.Id).Select(ExternalRefView).ToArray(),
                    force_operations = Resolve<IForceOperationStore>().GetAll().Where(o => o.TicketId == ticket.Id)
                });
            });
            app.Add("doctor", () => Emit(DiagnoseProject(connection, workspace, mewMew, actorName!)));
            app.Add("ready", ([Argument] string id) =>
            {
                EmitTicket(Value(ticketing.Value.Ready(new(id), actor)));
            });
            app.Add("hold", ([Argument] string id, string reason) => EmitTicket(Value(ticketing.Value.Transition(new(id), TicketStatus.OnHold, actor, reason))));
            app.Add("unhold", ([Argument] string id) => EmitTicket(Value(ticketing.Value.Unhold(new(id), actor, "Unhold"))));
            app.Add("transition", ([Argument] string id, string to, string reason, string? session = null) =>
                EmitTicket(commands.Value.Transition(new(id), Parse<TicketStatus>(to), actor, reason, session)));
            var workflowForCancel = Deferred<WorkflowCommands>();
            app.Add("cancel", ([Argument] string id, string reason) =>
            {
                var cancelled = commands.Value.Cancel(new(id), actor, reason);
                workflowForCancel.Value.ClosePendingCorrections(new(id));
                EmitTicket(cancelled);
            });
            app.Add("force-grant", (string reason) => Emit(commands.Value.Grant(actor, reason)));
            app.Add("force", ([Argument] string id, string to, string reason, string auth) =>
                EmitTicket(commands.Value.Force(new(id), Parse<TicketStatus>(to), actor, auth, reason, workspace)));
            var workflow = Deferred<WorkflowCommands>();
            app.Add("spawn", async ([Argument] string id, string? model = null, string sandbox = "workspace-write", string? prompt = null, string? progressWind = null) =>
                Emit(await workflow.Value.Spawn(new(id), actor, model, sandbox, prompt, progressWind)));
            app.Add("resume", async ([Argument] string id, string? prompt = null, string? promptFile = null, string? model = null) =>
                Emit(await workflow.Value.Resume(new(id), actor, prompt, promptFile, model)));
            app.Add("interrupt", async ([Argument] string id) => Emit(await workflow.Value.Interrupt(new(id))));
            var supervisor = Deferred<ExecutionSupervisor>();
            app.Add("execution show", ([Argument] string id) => Emit(supervisor.Value.GetIntent(id) ?? throw new ArgumentException("Intent not found.")));
            app.Add("execution reconcile", () => Emit(new { recoveryRequired = supervisor.Value.ReconcileExecution() }));
            app.Add("execution resolve", ([Argument] string id, int version, string kind, string reason, string evidence,
                bool executionAbsent = false, int? exitCode = null, DateTimeOffset? processExitObservedAt = null) =>
                Emit(supervisor.Value.ResolveExecution(id, version, actor, new(kind, reason, evidence, executionAbsent, exitCode, processExitObservedAt))));

            app.Add("execution resolve-legacy", ([Argument] string id, string kind, string reason, string evidence,
                bool executionAbsent = false, int? exitCode = null, DateTimeOffset? processExitObservedAt = null) =>
                Emit(supervisor.Value.ResolveLegacyExecution(Guid.Parse(id), actor, new(kind, reason, evidence, executionAbsent, exitCode, processExitObservedAt))));
            app.Add("report", async ([Argument] string id, string file, string? claims = null) =>
                Emit(await workflow.Value.Report(new(id), actor, file, claims)));
            app.Add("review", ([Argument] string id, string model = "human", string? session = null, string reason = "Stage 1 reviewed") =>
                Emit(workflow.Value.Review(new(id), actor, model, session ?? Guid.NewGuid().ToString("D"), reason)));
            app.Add("verdict", ([Argument] string id, string result, string reason, string model, string session,
                string? reasonCode = null, string? reasonLocation = null, string? reverses = null,
                string? prompt = null, string? promptFile = null) =>
            {
                if (result is not ("accept" or "reject" or "fail")) throw new ArgumentException("Result must be accept, reject or fail.");
                Emit(workflow.Value.Verdict(new(id), actor, Parse<VerdictDecision>(result), reason, model, session,
                    reasonCode, reasonLocation, reverses is null ? null : Guid.Parse(reverses), prompt, promptFile));
            });
            app.Add("correct", ([Argument] string id, string? prompt = null, string? promptFile = null, string? supersedes = null) =>
            {
                var result = workflow.Value.Correct(new(id), actor, prompt, promptFile, supersedes);
                if (result.EscalationWarning)
                    error.WriteLine("warning: this ticket already has two or more delivered corrections; treat another correction as an escalation signal (ask why, or change the lane) rather than a routine steer.");
                Emit(CorrectionView(result.Correction));
            });
            app.Add("correct list", ([Argument] string id) =>
            {
                var ticket = Required(id);
                Emit(Resolve<ICorrectionStore>().GetByTicket(ticket.Id).Select(CorrectionView).ToArray());
            });
            // The bridge to the external Issues (ISSUE-BRIDGE-1). The ticket stays the source of
            // truth: a reference is a mirror, never a driver of the ticket's state.
            var externalRefs = Deferred<IExternalRefStore>();
            app.Add("ref add", ([Argument] string id, string service, string repo, int number,
                string url, string role) =>
            {
                var ticket = Required(id);
                var reference = new ExternalRef(Guid.NewGuid(), ticket.Id,
                    Parse<VcsHost>(service.Replace("-", "_")), repo, number, url,
                    Parse<ExternalRefRole>(role.Replace("-", "_")), actor, Resolve<IClock>().UtcNow);
                Emit(ExternalRefView(externalRefs.Value.Register(reference)));
            });
            app.Add("ref list", ([Argument] string id) =>
            {
                var ticket = Required(id);
                Emit(externalRefs.Value.GetByTicket(ticket.Id).Select(ExternalRefView).ToArray());
            });
            app.Add("ref find", (string service, string repo, int number) =>
            {
                var host = Parse<VcsHost>(service.Replace("-", "_"));
                // The number alone does not name a ticket: every ticket that carries a
                // reference to that Issue is reported.
                Emit(externalRefs.Value.FindTickets(host, repo, number).Select(ticket => new
                {
                    ticket = TicketView(repository.Value.Get(ticket)!),
                    references = externalRefs.Value.GetByTicket(ticket).Select(ExternalRefView).ToArray()
                }).ToArray());
            });
            // The bridge that hands a ticket over to an external agent (ISSUE-BRIDGE-2). The
            // published Issue is a mirror: the kk ticket stays the source of truth and its state
            // never changes because of it.
            var issueBridge = Deferred<IssueBridgeService>();
            // The project the marker names: the root marker is the canonical identity, the named
            // project comes next, and the ticket prefix is the last resort so the marker always
            // carries something.
            string BridgeProjectId() =>
                ProjectRootIdentity.ProjectIdOf(workspace!) ?? projectId ?? prefix.TrimEnd('-');
            app.Add("issue publish", async ([Argument] string id, string host, string repo, string? assign = null) =>
            {
                var ticket = Required(id);
                var bridge = issueBridge.Value;
                bridge.InstructionRoot = mewMew;
                bridge.ProjectId = BridgeProjectId();
                bridge.WorkingDirectory = workspace!;
                var outcome = await bridge.PublishAsync(ticket.Id, Parse<VcsHost>(host.Replace("-", "_")), repo,
                    assign, actor);
                Emit(new
                {
                    ticket_id = ticket.Id.Value,
                    service = ExternalRefTokens.ServiceToken(outcome.Reference.Service),
                    repository = outcome.Reference.Repository,
                    number = outcome.Reference.Number,
                    url = outcome.Reference.Url,
                    role = ExternalRefTokens.RoleToken(outcome.Reference.Role),
                    ref_id = outcome.Reference.RefId.ToString("D"),
                    registered_by = outcome.Reference.RegisteredBy.Value,
                    created_at = outcome.Reference.CreatedAt,
                    already_published = outcome.AlreadyPublished
                });
            });
            // The bridge that reads the host side back (ISSUE-BRIDGE-3). The sync writes the two
            // staging files and nothing else: the kk ticket's state is never changed, the verdict
            // and the acceptance stay with the person in charge.
            var issueSync = Deferred<IssueSyncService>();
            app.Add("issue sync", async ([Argument] string id) =>
            {
                var ticket = Required(id);
                var sync = issueSync.Value;
                sync.StagingRoot = Path.Combine(workspace!, "MewMew", "Staging");
                sync.WorkingDirectory = workspace!;
                var outcome = await sync.SyncAsync(ticket.Id);
                // The result is reported either way: a failure carries its reason.
                if (!outcome.Ok) Environment.ExitCode = 1;
                Emit(IssueSyncView(outcome));
            });
            app.Add("issue sync --all", async () =>
            {
                var sync = issueSync.Value;
                sync.StagingRoot = Path.Combine(workspace!, "MewMew", "Staging");
                sync.WorkingDirectory = workspace!;
                // One broken ticket does not stop the round: every outcome is reported, and the
                // failure of a ticket is recorded with its reason in that ticket's log line.
                var outcomes = await sync.SyncAllAsync();
                if (outcomes.Any(outcome => !outcome.Ok)) Environment.ExitCode = 1;
                Emit(outcomes.Select(IssueSyncView).ToArray());
            });
            app.Add("accept", ([Argument] string id, string reason = "Boss final acceptance", string? session = null, string? auth = null) =>
                Emit(workflow.Value.Accept(new(id), actor, reason, session ?? Guid.NewGuid().ToString("D"), auth)));
            app.Add("document capture", ([Argument] string reference) =>
                Emit(documents.Value.Capture(reference, mewMew, actor, "manual")));
            app.Add("document versions", ([Argument] string reference) => Emit(documents.Value.Versions(reference)));
            var documentCommands = new DocumentCommands(() => documents.Value, workspace, Emit);
            app.Add("document restore", documentCommands.Restore);
            app.Add("archive restore", ([Argument] string id) => Emit(workflow.Value.RestoreArchive(Guid.Parse(id), actor)));
            app.Add("archive preserve", ([Argument] string id) => Emit(workflow.Value.PreserveArchive(Guid.Parse(id), actor)));
            app.Add("archive", ([Argument] string id, string action, string[] files, string? summary = null) =>
                Emit(workflow.Value.Archive(new(id), action, files, summary)));
            app.Add("archive list", (string? ticket = null, string? participant = null, string? summary = null) =>
                Emit(workflow.Value.ListArchives(ticket, participant, summary).Select(ArchiveView).ToArray()));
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
            var before = help ? null : outbox.Capture(remaining.Take(2).SequenceEqual(new[] { "project", "outbox" }));
            await app.RunAsync(remaining.ToArray());
            if (failure is not null) throw new ArgumentException(failure);
            if (helpMessages.Count > 0)
            {
                var text = string.Join(Environment.NewLine, helpMessages) + Environment.NewLine +
                    "Register --blocks <id[]>: This ticket blocks the specified tickets (stored as each specified ticket -> this ticket).\n" +
                    "Register --blocked-by <id[]>: This ticket is blocked by the specified tickets (stored as this ticket -> each specified ticket).\n" +
                    "Participant slots: register --implementer <participant-id> --auditor <participant-id> stores the implementer and auditor participant slots on the created ticket; assign <ticket-id> --implementer <participant-id> --auditor <participant-id> --clear-implementer --clear-auditor updates only the named slots and clears the others. Both fail explicitly for an unregistered participant or an unknown ticket. The slots are separate from --assignee, which stays an actor.\n" +
                    "Relations: relation add|remove <from> <to> --kind blocks|requires-info|relates; for blocks, from is blocked by to; requires-info and relates retain the from -> to direction.\n" +
                    "Verdict prompt: verdict <ticket-id> --result reject --reason <text> --model <model> --session <session> [--reason-code <code>] [--reason-location <path>] [--prompt <text> | --prompt-file <path>] stores the correction instruction with the rejection; the next spawn or resume of the ticket delivers it. Only a reject accepts a prompt, the two forms are mutually exclusive, and a blank or unreadable prompt is an argument error.\n" +
                    "Corrections: correct <ticket-id> (--prompt <text> | --prompt-file <path>) [--supersedes <correction-id>] registers a correction instruction outside a verdict, while the ticket is in progress, processed, in review, rejected, interrupted or on hold; only the ticket's auditor, a top-level auditor or the boss may register one, and registering when two or more corrections were already delivered prints an escalation warning without blocking. correct list <ticket-id> shows the ticket's corrections in registration order, and show includes their pending/delivered/superseded counts.\n" +
                    "External references: ref add <ticket-id> --service github|gitlab --repo <owner/name> --number <n> --url <url> --role bridge_issue|reference attaches an external Issue reference to the ticket; the registered values are kept as they were given and the URL and the number are not checked against each other. Registering the same (service, repository, number, role) twice on the same ticket is idempotent: the reference that is already there is returned. ref list <ticket-id> shows the ticket's references in registration order, ref find --service <service> --repo <owner/name> --number <n> shows the tickets that carry a reference to that Issue, and show includes the ticket's external_refs. The ticket stays the source of truth: a reference never changes the ticket's state.\n" +
                    "Issue bridge: issue publish <ticket-id> --host github|gitlab --repo <owner/name> [--assign <user>] publishes the ticket's instruction as an Issue on the host. The body is the instruction followed by the machine-readable marker <!-- kk: ticket=<ticket-id> project=<project-id> -->, and the title is the ticket's title. When an override file sits next to the instruction (the instruction's file name with .issue.md appended, so FOO_instruction.md is overridden by FOO_instruction.issue.md), its first non-empty line becomes the Issue's title (a leading '# ' is removed) and the rest of the file becomes the body; the machine-readable marker is appended the same way as before. An override without a title line is refused: the command ends with a non-zero exit code and the reason, and no Issue and no reference are left behind. The publication uses gh issue create (github) or glab issue create (gitlab); kk holds no token, so the access is delegated to the login state of that CLI, whose executable is replaceable through the global --github-cli / --gitlab-cli options. A successful publication registers an external reference with the role bridge_issue, which then shows up in ref list and in show. The publication is idempotent: when the ticket already carries a bridge_issue reference on the same host and repository, nothing is published, the reference that is already there is returned and already_published is true. When the CLI fails, no Issue is created, no reference is registered and the command ends with a non-zero exit code and the reason.\n" +
                    "Issue sync: issue sync <ticket-id> reads the state of the Issue and of the pull／merge requests tied to it back from the host (gh issue view / gh pr list, or the glab equivalents) and writes two files into the ticket's staging area: MewMew/Staging/<ticket-id>/issue-sync.json (the latest snapshot: the moment of the read, the state of the Issue, the pull／merge requests and the bridge state) and MewMew/Staging/<ticket-id>/issue-sync-log.jsonl (one appended line per sync). The bridge state is one of unpublished, published, working, in-review, delivered, returned or detached: a merged pull／merge request is delivered before the state of the Issue is looked at, a closed Issue detaches the bridge, an open Issue without a pull／merge request is published, a draft pull／merge request is working, an open one that is not a draft is in-review and a closed one is returned. issue sync --all syncs every ticket that carries a bridge_issue reference; one failing ticket does not stop the round, and its failure is recorded with its reason in its own log line. The sync writes the staging files and nothing else: the ticket's state is never changed, and the verdict and the acceptance stay with the person in charge.\n" +
                    "Archive: archive <ticket-id> --action <token> --files <paths> [--summary <text>] stores the files as a zip archive for the ticket; the summary defaults to the ticket title and the participant slots are frozen at build time. archive list [--ticket <ticket-id>] [--participant <participant-id>] [--summary <substring>] searches the archive index; the participant filter matches either frozen slot and the summary filter is a case-insensitive substring match. archive restore <archive-id> and archive preserve <archive-id> restore or preserve the stored zip.\n" +
                    "Tower client: --tower-url <url> (or MEOWVERSE_TOWER_URL), --tower-repository <name> (or MEOWVERSE_TOWER_REPOSITORY; default cscp); the actor token is read from the environment variable MEOWVERSE_TOWER_TOKEN and is never written to disk. tower hold <kind> <payload-json> [--ticket <id>] creates an entry and holds it for sending; tower push sends the held entries (an entry is marked as sent only when the tower takes it, a refused entry stays held with its reason); tower pull fetches the entries after the stored watermark and applies them into the local replica (the watermark moves only after the entries are applied); tower state shows the watermark, the held entries, the refusals and the replica. The client state lives in <MewMew>/tower-client.db, outside the kk schema.\nAnchor: anchor init|checkpoint --actor <registered-actor>; stores local checkpoints in <workspace>/.mewmew-anchor.\nContext: context (regenerate); context gc [--keep 5] [--min-age-hours 24] [--dry-run] (explicit generation cleanup).\nGlobal options: --registry-db <installed-app-db> (or MEOWVERSE_REGISTRY_DB; default $HOME/.local/share/meowverse/installation.db), --db <path> (or MEOWVERSE_DB), --project <id> (resolve through registry), --actor <actor-id>, --json\nWorkflow options: --workspace <dir> (or MEOWVERSE_WORKSPACE; fallback cwd), --mew-mew <dir> (or MEOWVERSE_MEW_MEW; fallback .mewmew under workspace), --fake-script <path>, --fake-scenario <name>\nProject discovery: missing paths use the nearest ancestor (including cwd) containing a .mewmew directory, up to the filesystem root: DB .mewmew/project.db, workspace project root, MewMew MewMew/ under root. Resolution: explicit --db / MEOWVERSE_DB → nearest root marker .meowverse/project.json via registry (or local .mewmew discovery without registry) → --project <id> via registry → guidance error when a registry is given. Registry project commands use the registry DB ahead of root markers; explicit --db / MEOWVERSE_DB still wins.\nProject: project init --plan <json> [--existing] | --resume <id>; project approve <presentation> --result <text> --decision approve; project show|present|resume <id>; project list; project switch <id> (legacy/informational only; selected means last switched project); project mark --project-id <id> [--root <dir>] [--force]. project language [<code>|--detect|--clear-override] uses the root-resolved project DB and accepts any active registered non-system actor. project wind [calm|breeze|gout] and project outbox [<path>|off] also use the root-resolved project DB; outbox changes require an active human boss and relative paths resolve against the workspace. Other project commands use the installation DB (--registry-db or --db). Use --existing to initialize an existing checkout while preserving its history and origin.\nDelegation: delegation grant --operations acceptance,force,push,merge,rollback --reason <text> [--milestone <id>] [--expires <datetime>]; delegation list; delegation revoke <id>; force/accept/vcs push/vcs merge --auth <delegation-id>. Money operations are excluded. Rollback: check out the milestone branch with a clean tree, then rollback <milestone> --target <ancestor> --auth <id> --what <failure> --why <cause> --avoidance <prevention>. Requires rollback and force scopes, records high importance memory before Git, restores the milestone tree in a new commit and compensates tickets to ready. Failed or pending rollback requires inspection of Git and event history before retry.\nParticipant: participant register <id> --name <display-name> --kind <human|persona|agent|external>  [--affiliation <text>] [--notes <text>]; participant list; participant show <id>; participant bind <id> --actor-id <actor-id>; participant unbind <id> --actor-id <actor-id>. Registration is idempotent: an already registered id keeps the stored participant unchanged. Binding fails explicitly for an unregistered participant or actor. The bound actor id uses --actor-id because --actor is the global acting-actor option.\nVCS options: --git-cli <path>, --github-cli <path>, --gitlab-cli <path>; vcs branch <ticket> --host github|gitlab --branch <name> --base-branch <name>; vcs approve <link> --operation push|merge --reason <text>; vcs push|merge <link> --auth <id>; vcs create <link> --title <text> [--body <text>]; vcs status <link>; vcs list <ticket>";
                if (json) Emit(new { help = text }); else output.WriteLine(text);
            }
            if (Environment.ExitCode == 0 && capture.Exception is null && (before is not null || initialOutboxExport))
                outbox.Publish(before ?? 0, error, initialOutboxExport);
            return Environment.ExitCode;
        }
        catch (Exception ex)
        {
            var mapped = ErrorMapper.FromException(capture.Exception ?? ex);
            if (json) output.WriteLine(JsonSerializer.Serialize(mapped, Json));
            else error.WriteLine(capture.Exception is ArgumentException && capture.IsBindingFailure ? mapped.Message :
                mapped == ErrorMapper.UnexpectedError ? mapped.Message : ex.Message);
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

    private static string DefaultRegistryPath() => Path.Combine(
        Environment.GetEnvironmentVariable("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        ".local", "share", "meowverse", "installation.db");

    private static (ProjectInitialization Project, string DatastorePath) ResolveRegisteredProject(string registryDb, string id)
    {
        if (!File.Exists(registryDb)) throw new ArgumentException($"Registry database does not exist: {registryDb}. Cannot resolve project '{id}'.");
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = registryDb, Mode = SqliteOpenMode.ReadOnly }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('project_initializations','projects')";
        if ((long)command.ExecuteScalar()! != 2) throw new ArgumentException($"Unknown registered project id '{id}'.");
        command.CommandText = "SELECT i.run_json,p.datastore_path FROM projects p JOIN project_initializations i ON i.project_id=p.project_id WHERE p.project_id=$id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) throw new ArgumentException($"Unknown registered project id '{id}'.");
        return (JsonSerializer.Deserialize<ProjectInitialization>(reader.GetString(0))!, reader.GetString(1));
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
        {
            var expected = JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());
            if (string.Equals(expected, name, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(expected.Replace("_", "", StringComparison.Ordinal), name.Replace("_", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase)) return value;
        }
        throw new ArgumentException($"Unknown {typeof(T).Name}: {name}");
    }

    private static object CorrectionView(Correction correction) => new
    {
        correction_id = correction.CorrectionId.ToString("D"),
        ticket_id = correction.TicketId.Value,
        source = Correction.SourceToken(correction.Source),
        verdict_id = correction.VerdictId?.ToString("D"),
        author = correction.Author,
        session = correction.Session,
        state = Correction.Token(correction.State),
        superseded_by = correction.SupersededBy?.ToString("D"),
        delivered_session_id = correction.DeliveredSessionId,
        prompt = correction.Prompt,
        created_at = correction.CreatedAt
    };

    private static object CorrectionCounts(ICorrectionStore store, TicketId id)
    {
        var counts = store.CountByState(id);
        return new { pending = counts.Pending, delivered = counts.Delivered, superseded = counts.Superseded };
    }

    private static object ExternalRefView(ExternalRef reference) => new
    {
        ref_id = reference.RefId.ToString("D"),
        ticket_id = reference.TicketId.Value,
        service = ExternalRefTokens.ServiceToken(reference.Service),
        repository = reference.Repository,
        number = reference.Number,
        url = reference.Url,
        role = ExternalRefTokens.RoleToken(reference.Role),
        registered_by = reference.RegisteredBy.Value,
        created_at = reference.CreatedAt
    };

    private static object IssueSyncView(IssueSyncOutcome outcome) => new
    {
        ticket_id = outcome.TicketId.Value,
        ok = outcome.Ok,
        bridge_state = outcome.BridgeState is null ? null : IssueBridgeStateTokens.Token(outcome.BridgeState.Value),
        reason = outcome.Reason,
        snapshot_path = outcome.SnapshotPath,
        log_path = outcome.LogPath
    };

    private static object TicketView(Ticket t) => new
    {
        id = t.Id.Value, t.Title, t.Kind, t.Status, t.PreviousStatus, assignee = t.Assignee?.Value,
        implementer_participant_id = t.ImplementerParticipant?.Value, auditor_participant_id = t.AuditorParticipant?.Value,
        t.InstructionRef, t.Milestone, t.BaselineJson, t.CreatedAt, t.UpdatedAt
    };

    private static object ArchiveView(ArchiveRecord r) => new
    {
        archive_id = r.ArchiveId, ticket = r.TicketId.Value, r.Seq, action = r.ActionKind, r.Summary,
        implementer_participant_id = r.ImplementerParticipant?.Value, auditor_participant_id = r.AuditorParticipant?.Value,
        r.ZipPath, r.ZipHash, r.CreatedAt
    };

    public sealed record Batch(BatchTicket[] Tickets, BatchRelation[]? Relations = null);
    public sealed record BatchTicket(string Key, string Title, string Kind = "implement", string? Assignee = null,
        string? InstructionRef = null, string? Milestone = null);
    public sealed record BatchRelation(string From, string To, string Kind);
}
