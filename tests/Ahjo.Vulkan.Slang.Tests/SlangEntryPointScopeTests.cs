using System.Globalization;

using Ahjo.Vulkan.Slang.Internal;
using Ahjo.Vulkan.Slang.Native;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Issue #255: what entry points declare as <c>uniform</c> parameters, asserted
/// against the decorations in the emitted SPIR-V.
/// </summary>
/// <remarks>
/// Nothing here needs a Vulkan device. The expected positions were read from
/// <c>v2026.22</c> modules; the ones that carry Slang's slot offset into a
/// parameter block pin that behaviour (design spec E18).
/// </remarks>
public sealed class SlangEntryPointScopeTests
{
    private readonly ITestOutputHelper _output;

    public SlangEntryPointScopeTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Every binding every entry point's module declares is reflected at the same
    /// set and binding, under the same name and with the same descriptor type.
    /// </summary>
    /// <param name="source">The fixture.</param>
    /// <param name="expected">
    /// <c>name set binding</c> triples, separated by <c>;</c>: positions that
    /// must be in the SPIR-V.
    /// </param>
    /// <param name="attribution">The reflection mode.</param>
    [Theory]
    [InlineData(ShaderFixtures.EntryTextureBesideGlobals, "tex 0 2;gB 1 0;t 1 1", SlangStageAttribution.ProgramStageUnion)]
    [InlineData(ShaderFixtures.EntryParameterBlock, "a 0 4;block 1 0;t 1 5;t2 1 6", SlangStageAttribution.ProgramStageUnion)]
    [InlineData(ShaderFixtures.EntryParameterBlock, "a 0 4;block 1 0;t 1 5;t2 1 6", SlangStageAttribution.PerEntryPointUsage)]
    [InlineData(ShaderFixtures.EntryNestedParameterBlock, "a 0 3;block 1 0;u 1 4;inner 2 0;t 2 4", SlangStageAttribution.ProgramStageUnion)]
    [InlineData(ShaderFixtures.EntryExplicitSetConstantBuffer, "cb 3 1;other 0 3", SlangStageAttribution.ProgramStageUnion)]
    [InlineData(ShaderFixtures.EntryResourcesInTwoStages, "a 1 0;b 0 2", SlangStageAttribution.ProgramStageUnion)]
    [InlineData(ShaderFixtures.EntryResourcesInTwoStages, "a 1 0;b 0 2", SlangStageAttribution.PerEntryPointUsage)]
    [InlineData(ShaderFixtures.EntryComputeResourcesAndData, "a 0 4;t 0 5", SlangStageAttribution.ProgramStageUnion)]
    public void Reflection_EntryPointBindings_MatchTheEmittedSpirv(
        string source,
        string expected,
        SlangStageAttribution attribution)
    {
        using var compiler = SlangCompiler.Create();

        foreach (Slang.SlangOptimizationLevel optimization in new[]
        {
            Slang.SlangOptimizationLevel.None,
            Slang.SlangOptimizationLevel.Default,
        })
        {
            using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
            using SlangProgram program = Compile(session, source);
            SlangReflection reflection = program.GetReflection(attribution);
            var reflected = new Dictionary<(uint Set, uint Binding), SlangDescriptorBinding>();

            for (int i = 0; i < reflection.DescriptorSetCount; i++)
            {
                foreach (SlangDescriptorBinding binding in reflection.Bindings(i))
                {
                    reflected.Add((reflection.SetIndex(i), binding.Slot), binding);
                }
            }

            var emitted = new Dictionary<(uint Set, uint Binding), string>();

            for (int e = 0; e < program.EntryPointCount; e++)
            {
                ReadOnlySpan<uint> words = program.Spirv(e);

                foreach ((uint set, uint binding, string name) in SpirvDecorations.ReadDescriptorBindings(words))
                {
                    _output.WriteLine($"{optimization} entry {e}: set={set} binding={binding} '{name}'");

                    string shortName = name[(name.LastIndexOf('.') + 1)..];

                    emitted[(set, binding)] = shortName;

                    Assert.True(
                        reflected.TryGetValue((set, binding), out SlangDescriptorBinding found),
                        $"({set}, {binding}) '{name}' is in the module and not in reflection.");
                    Assert.Equal(shortName, found.Name);

                    var declared = new SortedDictionary<(uint Slot, SlangBindingType Type), ShaderStages>();

                    SlangDescriptorHeap.Collect(words, set, program.EntryPoint(e).Stage, declared);

                    (uint Slot, SlangBindingType Type) key = Assert.Single(declared.Keys, k => k.Slot == binding);

                    Assert.Equal(
                        SlangVulkanMapping.MapBindingType(key.Type),
                        SlangVulkanMapping.MapBindingType(found.Type));
                }
            }

            foreach (string triple in expected.Split(';'))
            {
                string[] parts = triple.Split(' ');
                (uint Set, uint Binding) at = (
                    uint.Parse(parts[1], CultureInfo.InvariantCulture),
                    uint.Parse(parts[2], CultureInfo.InvariantCulture));

                Assert.True(emitted.TryGetValue(at, out string? name), $"No module declares {triple}.");
                Assert.Equal(parts[0], name);
            }

            if (source == ShaderFixtures.EntryResourcesInTwoStages)
            {
                Assert.Equal(ShaderStages.Vertex, reflected[(1, 0)].Stages);
                Assert.Equal(ShaderStages.Fragment, reflected[(0, 2)].Stages);
            }

            if (source == ShaderFixtures.EntryComputeResourcesAndData)
            {
                SlangPushConstantRange range = Assert.Single(reflection.PushConstantRanges.ToArray());

                Assert.Equal(4u, range.Size);
            }
        }
    }

    /// <summary>
    /// One entry point's ordinary data is one push-constant range, with that
    /// entry point's name and stage and the emitted member offsets.
    /// </summary>
    [Fact]
    public void Reflection_EntryPointData_IsOnePushRange()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, ShaderFixtures.EntryPushData);
        SlangReflection reflection = program.Reflection;

        SlangPushConstantRange range = Assert.Single(reflection.PushConstantRanges.ToArray());

        Assert.Equal("fragmentMain", range.Name);
        Assert.Equal(0u, range.Offset);
        Assert.Equal(48u, range.Size);
        Assert.Equal(ShaderStages.Fragment, range.Stages);

        Assert.True(reflection.TryGetPushConstantLayout(out SlangBufferLayout? layout));
        Assert.Equal("fragmentMain", layout.Name);
        Assert.Equal(48u, layout.Size);

        uint[] reflected = [.. layout.Members.ToArray().Select(static m => m.Offset)];
        uint[] emitted =
        [
            .. SpirvDecorations.ReadMemberOffsets(program.Spirv(0))
                .Where(static m => m.StructName == "EntryPointParams_std430")
                .OrderBy(static m => m.Index)
                .Select(static m => m.Offset),
        ];

        Assert.Equal([0u, 16u, 32u, 40u], reflected);
        Assert.Equal(reflected, emitted);
    }

    /// <summary>
    /// More than one push-constant block cannot be expressed as ranges, so both
    /// push members throw. The rest of reflection answers and the program
    /// generates.
    /// </summary>
    [Theory]
    [InlineData(ShaderFixtures.EntryPushDataInTwoStages, "'vertexMain', 'fragmentMain'")]
    [InlineData(ShaderFixtures.EntryPushDataSameName, "'vertexMain', 'fragmentMain'")]
    [InlineData(ShaderFixtures.EntryPushDataBesideGlobalBlock, "'gPush', 'fragmentMain'")]
    public void Reflection_MoreThanOnePushBlock_RefusesThePushMembers(string source, string names)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, source);
        SlangReflection reflection = program.Reflection;

        var fromRanges = Assert.Throws<NotSupportedException>(() => reflection.PushConstantRanges.Length);
        var fromLayout = Assert.Throws<NotSupportedException>(() => reflection.TryGetPushConstantLayout(out _));

        _output.WriteLine(fromRanges.Message);

        Assert.Contains($"more than one push-constant block ({names})", fromRanges.Message, StringComparison.Ordinal);
        Assert.Equal(fromRanges.Message, fromLayout.Message);

        Assert.Equal(0, reflection.DescriptorSetCount);
        Assert.Equal(2, reflection.EntryPointCount);
        Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(0)[0]);
    }

    /// <summary>
    /// The interface-layout conditions apply to an entry point's push block,
    /// except the structured-element one: a block that passes is reported with
    /// the emitted offsets, and one that does not makes both push members throw.
    /// </summary>
    [Theory]
    [InlineData(48, "uniform ISurface s, uniform float3 b, uniform float c", "s.shade() * b.x * c", 80u)]
    [InlineData(48, "uniform float a, uniform ISurface s, uniform float b", "s.shade() * a * b", null)]
    [InlineData(16, "uniform ISurface s, uniform int n", "s.shade() * float(n)", 36u)]
    public void Reflection_InterfaceInAnEntryPushBlock(
        int anyValueSize,
        string parameters,
        string expression,
        uint? size)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session,
            ShaderFixtures.EntryInterfacePushData(anyValueSize, parameters, expression),
            new SlangTypeConformance("Impl", "ISurface"));
        SlangReflection reflection = program.Reflection;

        if (size is not uint expected)
        {
            var fromRanges = Assert.Throws<NotSupportedException>(() => reflection.PushConstantRanges.Length);
            var fromLayout = Assert.Throws<NotSupportedException>(() => reflection.TryGetPushConstantLayout(out _));

            _output.WriteLine(fromRanges.Message);

            Assert.Contains("not a multiple of 16", fromRanges.Message, StringComparison.Ordinal);
            Assert.Equal(fromRanges.Message, fromLayout.Message);

            return;
        }

        Assert.Equal(expected, Assert.Single(reflection.PushConstantRanges.ToArray()).Size);
        Assert.True(reflection.TryGetPushConstantLayout(out SlangBufferLayout? layout));
        Assert.Equal(expected, layout.Size);

        List<(string StructName, string MemberName, uint Index, uint Offset)> emitted =
            SpirvDecorations.ReadMemberOffsets(program.Spirv(0));
        int compared = 0;

        foreach (SlangBufferMember member in layout.Members)
        {
            if (member.ParentIndex >= 0)
            {
                continue;
            }

            Assert.Equal(
                Assert.Single(
                    emitted,
                    m => m.StructName == "EntryPointParams_std430" && m.MemberName == member.Name).Offset,
                member.Offset);
            compared++;
        }

        Assert.Equal(parameters.Split(',').Length, compared);
    }

    private static SlangProgram Compile(
        SlangSession session,
        string source,
        params SlangTypeConformance[] conformances)
        => session.Compile(new SlangCompileRequest
        {
            ModuleName = "entryPointScope",
            Source = source,
            TypeConformances = conformances,
        });
}
