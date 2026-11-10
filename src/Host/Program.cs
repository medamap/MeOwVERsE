using MeOwVERsE.Common.Domain;
using MeOwVERsE.Common.Application;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MeOwVERsE.Host;

internal static class Program
{
    private static async Task Main(string[] args)
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(args);
        builder.Services.AddSingleton<CentralHub>();
        builder.Services.AddSingleton<IServiceNode, DummyNode>();
        using var host = builder.Build();

        await host.StartAsync();
        try
        {
            var hub = host.Services.GetRequiredService<CentralHub>();
            foreach (var node in host.Services.GetServices<IServiceNode>())
            {
                hub.Register(node);
            }

            await hub.InitializeAsync();
        }
        finally
        {
            await host.StopAsync();
        }
    }

    private sealed class DummyNode : IServiceNode
    {
        public string Name => "Dummy";
        public int Priority => 0;

        public Task InitializeAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Console.WriteLine($"Initialized {Name} (Priority: {Priority})");
            return Task.CompletedTask;
        }
    }
}
