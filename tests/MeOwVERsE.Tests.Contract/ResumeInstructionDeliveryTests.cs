using System.Text.Json;
using MeOwVERsE.KittenKitten.AgentDispatch.Domain;
using MeOwVERsE.KittenKitten.AgentDispatch.Infrastructure;
using MeOwVERsE.KittenKitten.Common.Domain;
using Xunit;

namespace MeOwVERsE.Tests.Contract;

/// <summary>PROMPT-1: every transport delivers the readable prompt — the operator instruction
/// among it — and applies a resume model override, or fails instead of running on the old model.</summary>
public sealed class ResumeInstructionDeliveryTests : IDisposable
{
    private const string Instruction = "直した指示：テストを先に直せ\n二行目";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "resume-delivery-" + Guid.NewGuid().ToString("N"));

    public ResumeInstructionDeliveryTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    /// <summary>The context file a resume references: the operator instruction is one of its fields.</summary>
    private string ContextFile()
    {
        var file = Path.Combine(directory, "resume-context.json");
        File.WriteAllText(file, JsonSerializer.Serialize(new
        {
            ticket = "KKT-0001",
            instruction_ref = "instruction.md",
            reports = Array.Empty<object>(),
            failure_context = (string?)null,
            rejections = Array.Empty<object>(),
            operator_instruction = Instruction
        }));
        return file;
    }

    /// <summary>The prompt the supervisor delivers: the instruction in readable form, then the context.</summary>
    private static string DeliveredPrompt(string contextFile)
    {
        var content = File.ReadAllText(contextFile);
        return $"# Operator instruction{Environment.NewLine}{Instruction}{Environment.NewLine}{content}";
    }

    private static string Script(string body)
    {
        var path = Path.Combine(Path.GetTempPath(), "resume-delivery-" + Guid.NewGuid().ToString("N") + ".sh");
        File.WriteAllText(path, body);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static JsonElement[] Messages(string log) =>
        File.ReadAllLines(log).Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToArray();

    [Fact(DisplayName = "PROMPT-1/7: the fake transport receives the operator instruction in the resume prompt")]
    public async Task FakeReceivesTheInstruction()
    {
        var context = ContextFile();
        await using var adapter = new FakeWorkerAdapter(new(Path.Combine(AppContext.BaseDirectory, "fake-cli", "fake-cli.sh")));
        var result = await adapter.ResumeAsync(new("11111111-2222-4333-8444-555555555555", directory,
            "workspace-write", "fake-model", context, DeliveredPrompt(context))).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        using var received = JsonDocument.Parse(completion.StandardOutput.First());
        Assert.Equal("resume", received.RootElement.GetProperty("operation").GetString());
        Assert.Equal("fake-model", received.RootElement.GetProperty("model").GetString());
        // The worker reads the instruction text, not a path to it.
        var prompt = received.RootElement.GetProperty("prompt").GetString()!;
        Assert.Contains(Instruction, prompt);
        Assert.DoesNotContain("\"prompt\":\"" + context + "\"", prompt);
    }

    [Fact(DisplayName = "PROMPT-1/7: the Codex transport receives the operator instruction in the resume prompt")]
    public async Task CodexReceivesTheInstruction()
    {
        var context = ContextFile();
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "codex-cli.py");
        var script = Script($"#!/bin/sh\nexport KKT_CODEX_SCENARIO='success'\nexec python3 '{fixture}' \"$@\"\n");
        await using var adapter = new CodexWorkerAdapter(script);
        var result = await adapter.ResumeAsync(new("11111111-2222-4333-8444-555555555555", directory,
            "workspace-write", "fake-model", context, DeliveredPrompt(context))).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        using var received = JsonDocument.Parse(completion.StandardOutput[0]);
        var arguments = received.RootElement.GetProperty("args").EnumerateArray().Select(a => a.GetString()).ToArray();
        // The delivered prompt carries the instruction text.
        Assert.Contains(Instruction, arguments[^1]);
        // The model reaches the resume invocation the way spawn passes its own.
        Assert.Equal("fake-model", arguments[Array.IndexOf(arguments, "-m") + 1]);
    }

    [Fact(DisplayName = "PROMPT-1/7: the AGY transport receives the operator instruction in the resume prompt")]
    public async Task AgyReceivesTheInstruction()
    {
        var context = ContextFile();
        var log = Path.Combine(directory, "agy.jsonl");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "agy-acp.py");
        var script = Script($"#!/bin/sh\nexport KKT_AGY_SCENARIO='success'\nexport KKT_AGY_LOG='{log}'\nexec python3 '{fixture}' \"$@\"\n");
        await using var adapter = new AgyAcpWorkerAdapter(script);
        var result = await adapter.ResumeAsync(new("recorded", directory, "workspace-write", "model-a",
            context, DeliveredPrompt(context))).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        var prompt = Assert.Single(Messages(log), m => m.TryGetProperty("method", out var name) && name.GetString() == "session/prompt");
        Assert.Contains(Instruction, prompt.GetProperty("params").GetProperty("prompt")[0].GetProperty("text").GetString());
    }

    [Fact(DisplayName = "PROMPT-1/7: the OpenCode transport receives the operator instruction in the resume prompt")]
    public async Task OpenCodeReceivesTheInstruction()
    {
        var context = ContextFile();
        var log = Path.Combine(directory, "opencode.jsonl");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "opencode-cli.py");
        var script = Script($"#!/bin/sh\nexport KKT_OPENCODE_SCENARIO='success'\nexport KKT_OPENCODE_LOG='{log}'\nexec python3 '{fixture}' \"$@\"\n");
        await using var adapter = new OpenCodeWorkerAdapter(script);
        var result = await adapter.ResumeAsync(new("ses_12345678901234567890123456", directory, "workspace-write",
            "test/model", context, DeliveredPrompt(context))).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        var completion = await result.Completion!.WaitAsync(Timeout);
        Assert.Null(completion.Error);
        var prompt = Assert.Single(Messages(log), m => m.TryGetProperty("method", out var name) && name.GetString() == "session/prompt");
        Assert.Contains(Instruction, prompt.GetProperty("params").GetProperty("prompt")[0].GetProperty("text").GetString());
    }

    [Fact(DisplayName = "PROMPT-1/8: an AGY resume on a different model lands the session on the new model")]
    public async Task AgyResumeAppliesTheNewModel()
    {
        var context = ContextFile();
        var log = Path.Combine(directory, "agy.jsonl");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "agy-acp.py");
        var script = Script($"#!/bin/sh\nexport KKT_AGY_SCENARIO='success'\nexport KKT_AGY_LOG='{log}'\nexec python3 '{fixture}' \"$@\"\n");
        await using var adapter = new AgyAcpWorkerAdapter(script);
        var result = await adapter.ResumeAsync(new("recorded", directory, "workspace-write", "model-b",
            context, DeliveredPrompt(context))).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Null((await result.Completion!.WaitAsync(Timeout)).Error);
        var applied = Assert.Single(Messages(log), m => m.TryGetProperty("method", out var name) && name.GetString() == "session/set_model");
        Assert.Equal("model-b", applied.GetProperty("params").GetProperty("modelId").GetString());
    }

    [Fact(DisplayName = "PROMPT-1/8: an OpenCode resume on a different model lands the session on the new model")]
    public async Task OpenCodeResumeAppliesTheNewModel()
    {
        var context = ContextFile();
        var log = Path.Combine(directory, "opencode.jsonl");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "opencode-cli.py");
        var script = Script($"#!/bin/sh\nexport KKT_OPENCODE_SCENARIO='success'\nexport KKT_OPENCODE_LOG='{log}'\nexec python3 '{fixture}' \"$@\"\n");
        await using var adapter = new OpenCodeWorkerAdapter(script);
        var result = await adapter.ResumeAsync(new("ses_12345678901234567890123456", directory, "workspace-write",
            "test/secondary", context, DeliveredPrompt(context))).WaitAsync(Timeout);
        Assert.True(result.Succeeded);
        Assert.Null((await result.Completion!.WaitAsync(Timeout)).Error);
        var applied = Assert.Single(Messages(log), m => m.TryGetProperty("method", out var name) && name.GetString() == "session/set_config_option");
        Assert.Equal("test/secondary", applied.GetProperty("params").GetProperty("value").GetString());
    }

    [Fact(DisplayName = "PROMPT-1/8: an AGY resume without a model setting fails and never prompts on the old model")]
    public async Task AgyResumeWithoutModelSettingFails()
    {
        var context = ContextFile();
        var log = Path.Combine(directory, "agy.jsonl");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "agy-acp.py");
        var script = Script($"#!/bin/sh\nexport KKT_AGY_SCENARIO='no-model-setting'\nexport KKT_AGY_LOG='{log}'\nexec python3 '{fixture}' \"$@\"\n");
        await using var adapter = new AgyAcpWorkerAdapter(script);
        var result = await adapter.ResumeAsync(new("recorded", directory, "workspace-write", "model-b",
            context, DeliveredPrompt(context))).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal("resume_model_unsupported", result.Error!.Code);
        // The worker was never prompted, so it never ran on the old model either.
        Assert.DoesNotContain(Messages(log), m => m.TryGetProperty("method", out var name) && name.GetString() == "session/prompt");
    }

    [Fact(DisplayName = "PROMPT-1/8: an OpenCode resume without a model setting fails and never prompts on the old model")]
    public async Task OpenCodeResumeWithoutModelSettingFails()
    {
        var context = ContextFile();
        var log = Path.Combine(directory, "opencode.jsonl");
        var fixture = Path.Combine(AppContext.BaseDirectory, "fake-cli", "opencode-cli.py");
        var script = Script($"#!/bin/sh\nexport KKT_OPENCODE_SCENARIO='no-model-setting'\nexport KKT_OPENCODE_LOG='{log}'\nexec python3 '{fixture}' \"$@\"\n");
        await using var adapter = new OpenCodeWorkerAdapter(script);
        var result = await adapter.ResumeAsync(new("ses_12345678901234567890123456", directory, "workspace-write",
            "test/secondary", context, DeliveredPrompt(context))).WaitAsync(Timeout);
        Assert.False(result.Succeeded);
        Assert.Equal("resume_model_unsupported", result.Error!.Code);
        // The worker was never prompted, so it never ran on the old model either.
        Assert.DoesNotContain(Messages(log), m => m.TryGetProperty("method", out var name) && name.GetString() == "session/prompt");
    }
}
