using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using MeOwVERsE.KittenKitten.Registry.Domain;
using MeOwVERsE.Nyajesty.Common.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Domain;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class Style3HostTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "style3-" + Guid.NewGuid().ToString("N"));
    private static readonly ActorId Top = new("top"), Worker = new("worker");
    private sealed class Clock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-11-20T00:00:00Z");
        public long UnixTimeSeconds => UtcNow.ToUnixTimeSeconds();
    }

    private (ServiceProvider Provider, TicketId Ticket) Setup(string mode, string response = "consultation response")
    {
        Directory.CreateDirectory(Path.Combine(root, "MewMew", "Instructions"));
        File.WriteAllText(Path.Combine(root, "MewMew", "Instructions", "work.md"), "original instruction with evidence");
        File.WriteAllText(Path.Combine(root, "response.txt"), response);
        File.WriteAllText(Path.Combine(root, "fake-top.sh"), """
            if [ "$3" = early ]; then exit 7; fi
            cat > "$1"
            case "$3" in
              fail) echo diagnostic >&2; exit 7 ;;
              timeout) sleep 15 ;;
              stdout) while :; do printf '0123456789abcdef'; done ;;
              stderr) while :; do printf '0123456789abcdef' >&2; done ;;
              combined) printf '0123456789012345678901234567890123456789'; printf '0123456789012345678901234567890123456789' >&2 ;;
              *) cat "$2"; echo diagnostic >&2 ;;
            esac
            """);
        var options = mode == "unconfigured" ? new Style3TopOptions() : new Style3TopOptions
        {
            Executable = mode == "launch" ? Path.Combine(root, "missing-executable") : "/bin/sh",
            Arguments = [Path.Combine(root, "fake-top.sh"), Path.Combine(root, "received.txt"), Path.Combine(root, "response.txt"), mode],
            TimeoutSeconds = 1,
            MaxOutputBytes = mode is "stdout" or "stderr" or "combined" ? 64 : 4096
        };
        var services = new ServiceCollection();
        services.AddSingleton<IClock>(new Clock());
        services.AddNyajestyPanels("Data Source=" + Path.Combine(root, "project.db") + ";Pooling=False", root, "MewMew", options);
        var p = services.BuildServiceProvider();
        var registry = p.GetRequiredService<RegistryService>();
        registry.RegisterActor(new(Top, "Top", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active,
            skillTags: [ConsultService.TopLevelTag]));
        registry.RegisterActor(new(Worker, "Worker", ActorKind.Manual, DateTimeOffset.UtcNow, state: ActorState.Active));
        var ticket = p.GetRequiredService<TicketingService>().RegisterTicket("work", Worker, instructionRef: "Instructions/work.md").Value!;
        return (p, ticket.Id);
    }

    private static Dictionary<string, string> Fields(TicketId ticket, ActorId? actor = null) => new()
    {
        ["action"] = "run_style3", ["actor"] = (actor ?? Top).Value, ["ticket"] = ticket.Value,
        ["executable"] = "/untrusted/request/command", ["arguments"] = "$(touch request-injection)"
    };

    [Theory]
    [InlineData("plain", "consultation response")]
    [InlineData("note", "{\"kind\":\"note\",\"body\":\"consultation response\"}")]
    [InlineData("proposal", "{\"kind\":\"proposal\",\"body\":\"consultation response\"}")]
    public async Task SharedPromptPackageReachesFixedTopAndExactlyOneRecordIsListed(string kind, string response)
    {
        var (p, ticket) = Setup("success", response);
        await using var provider = p;
        var before = JsonSerializer.Serialize(p.GetRequiredService<ITicketRepository>().Get(ticket));
        var events = p.GetRequiredService<ITicketEventStore>().GetAll().Count;
        var expected = await p.GetRequiredService<InstructionProposalService>().GeneratePromptAsync(Top, ticket);
        var api = p.GetRequiredService<INyajestyPanelApi>();
        Assert.NotNull(await api.ExecuteAsync("consultation", Fields(ticket)));
        Assert.Equal(expected.Text, File.ReadAllText(Path.Combine(root, "received.txt")));
        Assert.Contains("original instruction with evidence", expected.Text);
        Assert.Contains("50_memory.md", expected.Text);
        Assert.Equal(before, JsonSerializer.Serialize(p.GetRequiredService<ITicketRepository>().Get(ticket)));
        Assert.Equal(events + 1, p.GetRequiredService<ITicketEventStore>().GetAll().Count);
        var store = p.GetRequiredService<IConsultStore>();
        if (kind == "proposal")
        {
            var proposal = Assert.Single(p.GetRequiredService<ConsultService>().ListProposals(Top, ticket));
            Assert.Equal(ProposalState.Pending, proposal.State);
            Assert.Contains("Style-3 host run", proposal.Draft);
            Assert.Contains("fake-top.sh", proposal.Draft);
            Assert.Contains("consultation response", proposal.Draft);
            Assert.Empty(store.ListMemory());
        }
        else
        {
            var note = Assert.Single(store.ListMemory());
            Assert.Equal("consultation response", note.Body);
            Assert.Contains("style3-host:", note.SourceRef);
            Assert.Contains("fake-top.sh", note.SourceRef);
            Assert.Contains("actor:top;ticket:" + ticket.Value, note.SourceRef);
            Assert.Empty(store.ListProposals());
        }
        var display = string.Join("\n", api.Read("consultation").Sections.Select(s => s.Content));
        Assert.Contains("consultation response", display);
        Assert.Contains("fake-top.sh", display);
    }

    [Theory]
    [InlineData("unconfigured", "style3_unconfigured")]
    [InlineData("launch", "style3_launch_failed")]
    [InlineData("fail", "style3_exit_failed")]
    [InlineData("early", "style3_exit_failed")]
    [InlineData("timeout", "style3_timeout")]
    [InlineData("stdout", "style3_output_limit")]
    [InlineData("stderr", "style3_output_limit")]
    [InlineData("combined", "style3_output_limit")]
    public async Task FailedRunReturnsUnifiedErrorAndWritesNothing(string mode, string code)
    {
        var (p, ticket) = Setup(mode);
        await using var provider = p;
        var before = JsonSerializer.Serialize(p.GetRequiredService<ITicketRepository>().Get(ticket));
        var count = p.GetRequiredService<ITicketEventStore>().GetAll().Count;
        var ex = await Assert.ThrowsAsync<PanelOperationException>(() =>
            p.GetRequiredService<INyajestyPanelApi>().ExecuteAsync("consultation", Fields(ticket)));
        Assert.Equal(code, Error(ex).Code);
        using var error = JsonDocument.Parse(ex.ErrorJson);
        Assert.Equal(new[] { "code", "kind", "message", "details" }, error.RootElement.EnumerateObject().Select(f => f.Name));
        Assert.False(string.IsNullOrWhiteSpace(Error(ex).Message));
        Assert.Empty(p.GetRequiredService<IConsultStore>().ListMemory());
        Assert.Empty(p.GetRequiredService<IConsultStore>().ListProposals());
        Assert.Equal(before, JsonSerializer.Serialize(p.GetRequiredService<ITicketRepository>().Get(ticket)));
        Assert.Equal(count, p.GetRequiredService<ITicketEventStore>().GetAll().Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"kind\":\"verdict\",\"body\":\"accept\"}")]
    [InlineData("{\"kind\":\"proposal\",\"body\":\" \"}")]
    [InlineData("{broken")]
    public async Task InvalidResponseDoesNotRecordAnything(string response)
    {
        var (p, ticket) = Setup("success", response);
        await using var provider = p;
        var ex = await Assert.ThrowsAsync<PanelOperationException>(() =>
            p.GetRequiredService<INyajestyPanelApi>().ExecuteAsync("consultation", Fields(ticket)));
        Assert.Equal("style3_invalid_response", Error(ex).Code);
        Assert.Empty(p.GetRequiredService<IConsultStore>().ListMemory());
        Assert.Empty(p.GetRequiredService<IConsultStore>().ListProposals());
    }

    [Fact]
    public async Task WorkerCannotLaunchTop()
    {
        var (p, ticket) = Setup("success");
        await using var provider = p;
        var ex = await Assert.ThrowsAsync<PanelOperationException>(() =>
            p.GetRequiredService<INyajestyPanelApi>().ExecuteAsync("consultation", Fields(ticket, Worker)));
        Assert.Equal("auth_required", Error(ex).Code);
        Assert.False(File.Exists(Path.Combine(root, "received.txt")));
    }

    [Theory]
    [InlineData("success")]
    [InlineData("fail")]
    [InlineData("unconfigured")]
    public async Task HostStartupConfigurationAndHttpPanelUseTheSameRunOperation(string mode)
    {
        var (p, ticket) = Setup(mode);
        await using var provider = p;
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start(); var port = ((IPEndPoint)socket.LocalEndpoint).Port; socket.Stop();
        var source = new DirectoryInfo(AppContext.BaseDirectory);
        while (source is not null && !File.Exists(Path.Combine(source.FullName, "MeOwVERsE.sln"))) source = source.Parent;
        Assert.NotNull(source);
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var host = Path.Combine(source.FullName, "src", "Host", "bin", configuration, "net10.0", "MeOwVERsE.Host.dll");
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var arg in new[] { host, "--db", Path.Combine(root, "project.db"), "--workspace", root, "--mew-mew", "MewMew", "--port", port.ToString() })
            start.ArgumentList.Add(arg);
        if (mode != "unconfigured")
        {
            foreach (var arg in new[] { "--Style3Top:Executable", "/bin/sh", "--Style3Top:Arguments:0", Path.Combine(root, "fake-top.sh"),
                "--Style3Top:Arguments:1", Path.Combine(root, "received.txt"), "--Style3Top:Arguments:2", Path.Combine(root, "response.txt"),
                "--Style3Top:Arguments:3", mode }) start.ArgumentList.Add(arg);
        }
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            using var client = new HttpClient(new HttpClientHandler { CookieContainer = new() })
                { BaseAddress = new Uri($"http://localhost:{port}"), Timeout = TimeSpan.FromSeconds(5) };
            var timer = Stopwatch.StartNew();
            string page;
            while (true)
            {
                try { page = await client.GetStringAsync("/consultation"); break; }
                catch (HttpRequestException) when (!process.HasExited && timer.Elapsed < TimeSpan.FromSeconds(15))
                { await Task.Delay(50); }
            }
            Assert.Contains("name=action value='run_style3'", page);
            var fields = Fields(ticket);
            fields["__RequestVerificationToken"] = WebUtility.HtmlDecode(
                Regex.Match(page, "name='__RequestVerificationToken' value='([^']+)'").Groups[1].Value);
            using var result = await client.PostAsync("/consultation", new FormUrlEncodedContent(fields));
            if (mode == "success")
            {
                Assert.Equal(HttpStatusCode.OK, result.StatusCode);
                var display = await client.GetStringAsync("/consultation");
                Assert.Contains("consultation response", display);
                Assert.Contains("style3-host:", display);
                Assert.Single(p.GetRequiredService<IConsultStore>().ListMemory());
            }
            else
            {
                Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
                using var error = JsonDocument.Parse(await result.Content.ReadAsStringAsync());
                Assert.Equal(mode == "fail" ? "style3_exit_failed" : "style3_unconfigured", error.RootElement.GetProperty("code").GetString());
                Assert.Equal(new[] { "code", "kind", "message", "details" }, error.RootElement.EnumerateObject().Select(f => f.Name));
                Assert.Empty(p.GetRequiredService<IConsultStore>().ListMemory());
                Assert.Empty(p.GetRequiredService<IConsultStore>().ListProposals());
            }
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            await Task.WhenAll(stdout, stderr);
        }
    }

    private static AdapterError Error(PanelOperationException ex) => JsonSerializer.Deserialize<AdapterError>(ex.ErrorJson)!;

    public void Dispose() => Directory.Delete(root, true);
}
