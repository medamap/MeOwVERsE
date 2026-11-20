using Assembly = System.Reflection.Assembly;
using ArchUnitNET.Domain;
using ArchLoader = ArchUnitNET.Loader.ArchLoader;
using MeOwVERsE.Common.Application;
using MeOwVERsE.Common.Domain;
using MeOwVERsE.Global.Domain;
using MeOwVERsE.KittenKitten.Core.Application;
using Xunit;
using Xunit.Abstractions;

namespace MeOwVERsE.Tests.Contract;

public sealed class ArchitectureTests(ITestOutputHelper output)
{
    // The project references copy every responsibility to the test output. Discover
    // them explicitly instead of relying on whichever assemblies a test has used.
    // Loading/analysis errors must fail the tests, never produce an empty fallback.
    private static readonly Assembly[] ResponsibilityAssemblies = Directory
        .EnumerateFiles(AppContext.BaseDirectory, "MeOwVERsE.*.dll")
        .Where(path => !Path.GetFileName(path).StartsWith("MeOwVERsE.Tests.", StringComparison.Ordinal))
        .OrderBy(path => path, StringComparer.Ordinal)
        .Select(path => Assembly.LoadFrom(path))
        .ToArray();

    private static readonly Architecture Architecture = new ArchLoader()
        .LoadAssemblies(ResponsibilityAssemblies).Build();

    // Include member dependencies explicitly: signatures and method bodies matter
    // just as much as inheritance and interface declarations.
    private static readonly (IType Origin, IType Target)[] Dependencies = Architecture.Types
        .SelectMany(type => type.Dependencies.Concat(type.Members.SelectMany(member => member.Dependencies)))
        .Select(dependency => (dependency.Origin, dependency.Target))
        .Distinct()
        .ToArray();

    [Fact(DisplayName = "ARCH-01: Domain does not depend on outer layers")]
    public void ARCH_01_DomainDoesNotDependOnOuterLayers() => AssertNoDependencies("ARCH-01",
        (origin, target) => LayerOwner(origin, "Domain") is not null &&
            new[] { "Application", "Infrastructure", "Presentation" }
                .Any(layer => LayerOwner(target, layer) is not null));

    [Fact(DisplayName = "ARCH-02: Responsibilities do not depend on siblings")]
    public void ARCH_02_ResponsibilitiesDoNotDependOnSiblings() => AssertNoDependencies("ARCH-02",
        (origin, target) => IsSiblingDependency(origin, target));

    [Fact(DisplayName = "ARCH-03: Global and Common do not depend on upper responsibilities")]
    public void ARCH_03_SharedResponsibilitiesDoNotDependOnUpperResponsibilities() => AssertNoDependencies("ARCH-03",
        (origin, target) =>
            (InNamespace(origin, "MeOwVERsE.Global") && InNamespace(target, "MeOwVERsE.Common")) ||
            ((InNamespace(origin, "MeOwVERsE.Global") || InNamespace(origin, "MeOwVERsE.Common")) &&
                (InNamespace(target, "MeOwVERsE.KittenKitten") || InNamespace(target, "MeOwVERsE.Nyajesty"))));

    [Fact(DisplayName = "ARCH-04: Presentation does not depend on its Infrastructure")]
    public void ARCH_04_PresentationDoesNotDependOnOwnInfrastructure() => AssertNoDependencies("ARCH-04",
        (origin, target) => LayerOwner(origin, "Presentation") is { } owner &&
            LayerOwner(target, "Infrastructure") == owner);

    [Fact(DisplayName = "Nyajesty Presentation uses API clients, never KittenKitten internals")]
    public void NyajestyPresentationDoesNotDependOnKittenKitten() => AssertNoDependencies("NYAJESTY-PRESENTATION",
        (origin, target) => InNamespace(origin, "MeOwVERsE.Nyajesty") && LayerOwner(origin, "Presentation") is not null &&
            InNamespace(target, "MeOwVERsE.KittenKitten"));

    [Fact(DisplayName = "ARCH-05: Loaded architecture is complete and contains every anchor")]
    public void ARCH_05_LoadedArchitectureIsComplete()
    {
        Assert.NotEmpty(ResponsibilityAssemblies);
        Assert.NotEmpty(Architecture.Types);
        output.WriteLine($"Loaded {ResponsibilityAssemblies.Length} responsibility assemblies, {Architecture.Types.Count()} types, {Dependencies.Length} dependency edges.");
        foreach (var assembly in ResponsibilityAssemblies) output.WriteLine(assembly.GetName().Name);
        foreach (var target in Dependencies.Select(edge => edge.Target).Where(type => type.Namespace is null).Distinct())
            output.WriteLine($"Dependency without namespace: {target.FullName}");
        var loadedNames = Architecture.Types.Select(type => type.FullName).ToHashSet(StringComparer.Ordinal);
        Type[] anchors = [typeof(MvMessage), typeof(CentralHub), typeof(ResponsibilityGateway),
            typeof(IServiceNode), typeof(IDeadLetterSink), typeof(MeOwVERsE.Nyajesty.Board.Presentation.NyajestyWeb)];
        foreach (var anchor in anchors)
            Assert.True(loadedNames.Contains(anchor.FullName!), $"ARCH-05: missing anchor {anchor.FullName}");

        // Also catch partial loading of a responsibility with no anchor (including
        // future ones). Check all declared types, not just a hard-coded count.
        foreach (var assembly in ResponsibilityAssemblies)
        {
            var declaredTypes = assembly.GetTypes().Where(type => type.Namespace is not null &&
                type.Namespace.StartsWith("MeOwVERsE.", StringComparison.Ordinal) && !type.IsNested).ToArray();
            Assert.NotEmpty(declaredTypes);
            foreach (var type in declaredTypes)
            {
                Assert.True(loadedNames.Contains(type.FullName!), $"ARCH-05: missing type {type.FullName}");
                Assert.Contains(Architecture.Types, loaded => loaded.FullName == type.FullName &&
                    loaded.Namespace?.FullName == type.Namespace);
            }
        }
    }

    private static void AssertNoDependencies(string rule, Func<string, string, bool> forbidden)
    {
        var violations = Dependencies
            // ArchUnitNET represents generic parameters (e.g. !0) without a namespace.
            // Actual responsibility types must retain their namespace (checked by ARCH-05).
            .Where(edge => forbidden(edge.Origin.Namespace?.FullName ?? "", edge.Target.Namespace?.FullName ?? ""))
            .Select(edge => $"{edge.Origin.FullName} -> {edge.Target.FullName}")
            .Distinct().OrderBy(edge => edge, StringComparer.Ordinal).ToArray();
        Assert.True(violations.Length == 0, $"{rule} forbidden dependencies:{Environment.NewLine}" +
            string.Join(Environment.NewLine, violations));
    }

    private static bool InNamespace(string value, string root) => value == root ||
        value.StartsWith(root + ".", StringComparison.Ordinal);

    private static string? LayerOwner(string value, string layer)
    {
        if (!InNamespace(value, "MeOwVERsE")) return null;
        var parts = value.Split('.');
        var index = Array.IndexOf(parts, layer);
        return index >= 2 ? string.Join(".", parts.Take(index)) : null;
    }

    private static bool IsSiblingDependency(string origin, string target)
    {
        foreach (var group in new[] { "KittenKitten", "Nyajesty" })
        {
            var root = $"MeOwVERsE.{group}";
            if (!InNamespace(origin, root) || !InNamespace(target, root)) continue;
            var sourceParts = origin.Split('.');
            var targetParts = target.Split('.');
            if (sourceParts.Length < 3 || targetParts.Length < 3) continue;
            var sourceRole = sourceParts[2];
            var targetRole = targetParts[2];
            if (sourceRole == "Common" || (group == "KittenKitten" && sourceRole == "Core")) continue;
            if (targetRole == "Common" || (group == "KittenKitten" && targetRole == "Core")) continue;
            if (sourceRole != targetRole) return true;
        }
        return false;
    }
}
