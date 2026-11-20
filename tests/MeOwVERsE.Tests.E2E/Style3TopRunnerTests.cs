using MeOwVERsE.KittenKitten.Common.Domain;
using MeOwVERsE.Nyajesty.Consultation.Application;
using MeOwVERsE.Nyajesty.Consultation.Infrastructure;
using Xunit;

namespace MeOwVERsE.Tests.E2E;

public sealed class Style3TopRunnerTests
{
    [Theory]
    [InlineData("exit 7", "style3_exit_failed")]
    [InlineData("exit 0", "style3_io_failed")]
    [InlineData("sleep 15", "style3_timeout")]
    [InlineData("while :; do printf '0123456789abcdef'; done", "style3_output_limit")]
    public async Task ClosedStdinWaitsForExitBeforeClassifyingWriteFailure(string action, string code)
    {
        var runner = new Style3TopRunner(new Style3TopOptions
        {
            Executable = "/bin/sh",
            // Close the read end without consuming any input. The delay makes the
            // write fail while the child is still alive, before its final outcome.
            Arguments = ["-c", "exec 0<&-; sleep 0.1; " + action],
            TimeoutSeconds = 5,
            MaxOutputBytes = 64
        });
        // Far larger than the pipe buffer: the write must fail, even if the
        // parent starts sending before the child closes stdin.
        var package = new string('x', 4 * 1024 * 1024);

        var error = await Assert.ThrowsAsync<FrameworkErrorException>(() =>
            runner.RunAsync(package, CancellationToken.None));

        Assert.Equal(code, error.Error.Code);
    }
}
