using System.Diagnostics;
using MeOwVERsE.KittenKitten.AgentDispatch.Application;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.KittenKitten.Core.Domain;
using MeOwVERsE.KittenKitten.Registry.Application;
using Microsoft.Extensions.DependencyInjection;

if (args[0] is "worker" or "worker-exit")
{
    using var process = Process.GetCurrentProcess();
    File.WriteAllText(args[1], process.Id + "\n" + process.StartTime.ToUniversalTime().ToString("O"));
    File.AppendAllText(args[1] + ".launches", process.Id + "\n");
    Console.WriteLine("11111111-2222-4333-8444-555555555555");
    if (args[0] == "worker") await Task.Delay(Timeout.Infinite);
    return;
}
var services = new ServiceCollection();
services.AddRegistrySqlite(args[0]);
services.AddAgentDispatchSqlite(args[0], new("unused"));
services.AddSingleton<IWorkerAdapterResolver>(new WorkerAdapterResolver(new Dictionary<CliKind, IWorkerAdapter> { [CliKind.Fake] = new FixtureAdapter(args[4], args.Length > 5 && bool.Parse(args[5])) }));
services.AddSingleton<IExecutionObserver>(new Barrier(args[3]));
await using var provider = services.BuildServiceProvider();
var supervisor = provider.GetRequiredService<ExecutionSupervisor>();
var result = await supervisor.StartExecution(new(args[2]), new("fake-worker"),
    new(args[2], "instruction.md", args[1], "workspace-write", "fake-model", "prompt.md"));
if (args[3] is "stopping" or "stop_observed") await supervisor.InterruptExecution(new(args[2]));
Console.WriteLine("result:" + result.Error?.Code);
if (result.Completion is not null) await result.Completion;

sealed class Barrier(string boundary) : IExecutionObserver
{
    public async Task Observe(string stage, ExecutionIntent intent)
    {
        if (stage != boundary) return;
        Console.WriteLine("barrier:" + stage);
        await Task.Delay(Timeout.Infinite);
    }
}
sealed class FixtureAdapter(string marker, bool childExits) : IWorkerAdapter
{
    public Task<ProbeResult> ProbeAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public async Task<SpawnResult> SpawnAsync(SpawnRequest request, CancellationToken cancellationToken = default)
    {
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, UseShellExecute = false };
        info.ArgumentList.Add(typeof(FixtureAdapter).Assembly.Location); info.ArgumentList.Add(childExits ? "worker-exit" : "worker"); info.ArgumentList.Add(marker);
        var child = Process.Start(info)!;
        var id = await child.StandardOutput.ReadLineAsync(cancellationToken);
        async Task<WorkerCompletion> Finish()
        {
            await child.WaitForExitAsync();
            return new(child.ExitCode, !childExits, null, [], []);
        }
        var completion = Finish();
        if (childExits) await completion;
        return new(id, DateTimeOffset.UtcNow, null, completion)
        {
            InterruptOwnedRun = async _ => { child.Kill(entireProcessTree: true); await completion; return new(true, null); }
        };
    }
    public Task<SpawnResult> ResumeAsync(ResumeRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<InterruptResult> InterruptAsync(string sessionRef, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
