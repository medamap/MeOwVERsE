using System.Text.Json;
using MeOwVERsE.Conformance.Application;
using MeOwVERsE.Conformance.Infrastructure;

namespace MeOwVERsE.Conformance.Presentation;

/// <summary>
/// The conformance harness command line.
/// The harness reads the fixture set, calls the HTTP API of the tower under test and compares the
/// responses with the goldens. The same harness serves the C# implementation and the PHP one.
/// </summary>
public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        var options = CommandLineOptions.Parse(args);
        if (options is null) return 2;

        try
        {
            var root = FixtureSetLoader.ResolveRoot(options.Fixtures);
            var loader = new FixtureSetLoader(root);

            if (options.SelfTest)
            {
                var checker = new FixtureConsistencyChecker(loader);
                var results = checker.Check();
                var selfReport = ConformanceReport.Create("self-test", results);
                Emit(selfReport, options);
                return selfReport.Failed == 0 ? 0 : 1;
            }

            if (options.StubOnly)
            {
                var scopeTokens = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["full"] = "token-full",
                    ["emulator"] = "token-emulator",
                    ["sound"] = "token-sound",
                    ["external"] = "token-external",
                    ["frozen"] = "token-frozen",
                    ["boss"] = "token-boss",
                    ["auditor"] = "token-auditor"
                };
                using var stub = new StubTower(options.StubPort, scopeTokens, options.Defect);
                stub.Start();
                stub.ServeInBackground();
                Console.WriteLine($"stub tower listening on {stub.Prefix}");
                Thread.Sleep(TimeSpan.FromSeconds(options.StubSeconds));
                return 0;
            }

            if (options.Stub) return RunAgainstStub(options);

            if (options.VerifyHarness) return VerifyHarness(options, loader);

            if (string.IsNullOrWhiteSpace(options.BaseUrl))
            {
                Console.Error.WriteLine("Either --base-url <url>, --self-test or --verify-harness is required.");
                return 2;
            }

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
            var transport = new HttpTowerTransport(client, options.BaseUrl);
            var settings = new TowerSettings
            {
                BaseUrl = options.BaseUrl,
                Repository = options.Repository,
                Token = options.Token,
                ScopeTokens = options.ScopeTokens,
                Version = options.Version
            };
            var runner = new ConformanceRunner(loader, transport, settings);
            var report = await runner.RunAsync(CancellationToken.None).ConfigureAwait(false);
            Emit(report, options);
            return report.Failed == 0 ? 0 : 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"conformance harness failed: {exception.Message}");
            if (options.Verbose) Console.Error.WriteLine(exception.ToString());
            return 2;
        }
    }

    /// <summary>
    /// Runs the suite against the reference stub once without a defect and once per defect.
    /// The run without a defect must pass every case, and each defect must turn at least one
    /// case into a failure. This proves that the harness can tell a correct implementation from
    /// a wrong one, which is the whole point of the conformance suite.
    /// </summary>
    private static int VerifyHarness(CommandLineOptions options, FixtureSetLoader loader)
    {
        var defects = new[] { "idempotency", "hash", "scope", "authority", "content", "name", "version", "visibility", "lease", "epoch", "extend", "addressing", "front", "routing", "deleted" };
        var failures = 0;

        var clean = RunAgainstStub(options, defect: null, report: false);
        Console.WriteLine($"defect none        : {(clean == 0 ? "all cases pass" : "FAILED - the suite rejects the reference tower")}");
        if (clean != 0) failures++;

        foreach (var defect in defects)
        {
            var code = RunAgainstStub(options, defect, report: false);
            var caught = code != 0;
            Console.WriteLine($"defect {defect,-12}: {(caught ? "detected" : "NOT DETECTED")}");
            if (!caught) failures++;
        }

        Console.WriteLine(failures == 0
            ? "harness verification: the suite accepts the reference tower and detects every injected defect."
            : $"harness verification: {failures} problem(s).");
        return failures == 0 ? 0 : 1;
    }

    private static int RunAgainstStub(CommandLineOptions options) =>
        RunAgainstStub(options, options.Defect, report: true);

    /// <summary>
    /// Runs the harness against the reference stub. This proves the harness end to end: the probes
    /// are sent over HTTP and the responses are compared exactly as they are against a real tower.
    /// </summary>
    private static int RunAgainstStub(CommandLineOptions options, string? defect, bool report)
    {
        var scopeTokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["full"] = "token-full",
            ["emulator"] = "token-emulator",
            ["sound"] = "token-sound",
            ["external"] = "token-external",
            ["frozen"] = "token-frozen",
            ["boss"] = "token-boss",
            ["auditor"] = "token-auditor"
        };
        var port = NextFreePort();
        using var stub = new StubTower(port, scopeTokens, defect);
        stub.Start();
        stub.ServeInBackground();
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds) };
            var transport = new HttpTowerTransport(client, stub.Prefix);
            var settings = new TowerSettings
            {
                BaseUrl = stub.Prefix,
                Repository = options.Repository,
                Token = "token-full",
                ScopeTokens = scopeTokens,
                Version = options.Version
            };
            var loader = new FixtureSetLoader(FixtureSetLoader.ResolveRoot(options.Fixtures));
            var runner = new ConformanceRunner(loader, transport, settings);
            var conformanceReport = runner.RunAsync(CancellationToken.None).GetAwaiter().GetResult();
            if (report) Emit(conformanceReport, options);
            return conformanceReport.Failed == 0 ? 0 : 1;
        }
        finally
        {
            stub.Stop();
        }
    }

    /// <summary>Finds a free port so that concurrent runs do not collide.</summary>
    private static int NextFreePort()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void Emit(ConformanceReport report, CommandLineOptions options)
    {
        if (options.ReportPath is not null)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(options.ReportPath));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(options.ReportPath,
                JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }

        if (options.Verbose)
        {
            foreach (var result in report.Results)
            {
                var status = result.Passed ? "PASS" : "FAIL";
                Console.WriteLine($"{status} {result.CaseId}{(result.Detail is null ? "" : $" ({result.Detail})")}");
                if (!result.Passed && result.Failure is not null)
                    Console.WriteLine($"     reason: {result.Failure}{(result.Detail is null ? "" : $" - {result.Detail}")}");
            }
        }

        Console.WriteLine($"conformance: {report.Passed}/{report.Checked} passed, {report.Failed} failed (target {report.BaseUrl})");
    }
}

/// <summary>Command line options of the harness.</summary>
public sealed record CommandLineOptions
{
    public string? BaseUrl { get; init; }
    public string? Fixtures { get; init; }
    public string? Token { get; init; }
    public string? ReportPath { get; init; }
    public string Repository { get; init; } = "cscp";
    public string Version { get; init; } = "v1";
    public bool SelfTest { get; init; }
    public bool Stub { get; init; }
    public bool StubOnly { get; init; }
    /// <summary>Runs the defect matrix to prove that the harness detects a wrong implementation.</summary>
    public bool VerifyHarness { get; init; }
    /// <summary>The defect the reference tower introduces. It proves that the harness detects it.</summary>
    public string? Defect { get; init; }
    public int StubPort { get; init; } = 18731;
    public int StubSeconds { get; init; } = 60;
    public bool Verbose { get; init; }
    public int TimeoutSeconds { get; init; } = 30;
    public Dictionary<string, string> ScopeTokens { get; init; } = new(StringComparer.Ordinal);

    public static CommandLineOptions? Parse(string[] args)
    {
        if (args.Contains("--help", StringComparer.Ordinal) || args.Contains("-h", StringComparer.Ordinal))
        {
            PrintUsage();
            return null;
        }

        string? baseUrl = null, fixtures = null, token = null, reportPath = null, repository = "cscp", version = "v1";
        var selfTest = false;
        var stub = false;
        var verbose = false;
        var timeout = 30;
        var stubPort = 18731;
        var stubSeconds = 60;
        var stubOnly = false;
        var verifyHarness = false;
        string? defect = null;
        var scopeTokens = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            string Next(string name)
            {
                if (index + 1 >= args.Length) throw new ArgumentException($"{name} requires a value.");
                return args[++index];
            }
            switch (argument)
            {
                case "--base-url": baseUrl = Next("--base-url"); break;
                case "--fixtures": fixtures = Next("--fixtures"); break;
                case "--token": token = Next("--token"); break;
                case "--report": reportPath = Next("--report"); break;
                case "--repository": repository = Next("--repository"); break;
                case "--protocol-version": version = Next("--protocol-version"); break;
                case "--timeout": timeout = int.Parse(Next("--timeout")); break;
                case "--scope-token":
                    var pair = Next("--scope-token");
                    var separator = pair.IndexOf('=');
                    if (separator <= 0) throw new ArgumentException("--scope-token expects <scope>=<token>.");
                    scopeTokens[pair[..separator]] = pair[(separator + 1)..];
                    break;
                case "--self-test": selfTest = true; break;
                case "--stub": stub = true; break;
                case "--stub-only": stubOnly = true; break;
                case "--verify-harness": verifyHarness = true; break;
                case "--defect": defect = Next("--defect"); break;
                case "--stub-seconds": stubSeconds = int.Parse(Next("--stub-seconds")); break;
                case "--stub-port": stubPort = int.Parse(Next("--stub-port")); break;
                case "--verbose": verbose = true; break;
                default:
                    throw new ArgumentException($"Unknown argument: {argument}");
            }
        }

        return new CommandLineOptions
        {
            BaseUrl = baseUrl,
            Fixtures = fixtures,
            Token = token,
            ReportPath = reportPath,
            Repository = repository,
            Version = version,
            SelfTest = selfTest,
            Stub = stub,
            StubOnly = stubOnly,
            VerifyHarness = verifyHarness,
            Defect = defect,
            StubPort = stubPort,
            StubSeconds = stubSeconds,
            Verbose = verbose,
            TimeoutSeconds = timeout,
            ScopeTokens = scopeTokens
        };
    }

    private static void PrintUsage() => Console.WriteLine(
        """
        Tower conformance harness.

          --base-url <url>          Base URL of the tower under test (C# or PHP implementation).
          --fixtures <dir>          Fixture directory. Defaults to tests/conformance/v1.
          --token <token>           Actor token used for the probes.
          --scope-token <name=tok>  Actor token for a named scope (repeatable).
          --repository <name>       Repository name without the .mewmew suffix. Default cscp.
          --protocol-version <ver>  Protocol version code. Default v1.
          --timeout <seconds>       HTTP timeout. Default 30.
          --report <path>           Write a JSON report to the path.
          --self-test               Check the fixture set against itself. No tower is needed.
          --stub                    Run against the reference stub. Proves the harness end to end.
          --stub-port <port>        Port of the reference stub. Default 18731.
          --stub-only               Serve the reference stub without running the suite.
          --verify-harness          Run the defect matrix against the reference stub.
          --defect <name>           Make the reference stub introduce a defect, to prove the harness detects it.
          --stub-seconds <n>        How long the stub serves in --stub-only mode. Default 60.
          --verbose                 Print every case.
        """);
}
