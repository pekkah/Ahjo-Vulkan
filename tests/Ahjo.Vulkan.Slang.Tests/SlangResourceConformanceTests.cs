using Ahjo.Vulkan.Native;
using Ahjo.Vulkan.Slang.Native;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Issue #255: an interface implementation that holds a resource. What Slang
/// does with it, where this package refuses the result, and the alternatives
/// that emit valid SPIR-V.
/// </summary>
/// <remarks>
/// Nothing here needs a Vulkan device. The split between this package's refusal,
/// Slang's <c>E41014</c> and Slang's <c>E33080</c> was measured on
/// <c>v2026.22</c>; a pin bump that moves a program from one to another fails
/// here on purpose.
/// </remarks>
public sealed class SlangResourceConformanceTests
{
    private readonly ITestOutputHelper _output;

    public SlangResourceConformanceTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// One conformance to a resource-carrying type: the program links and
    /// reflects, Slang reports success, and <c>Spirv</c> refuses the module.
    /// </summary>
    /// <remarks>
    /// <b>If this fails because Slang now reports <c>E41014</c>, retire the
    /// guard</b> — the steps are in
    /// <c>docs/upstream/slang-singleton-conformance-opaque-bitcast.md</c>.
    /// </remarks>
    [Theory]
    [InlineData("Glossy", Slang.SlangOptimizationLevel.None, SlangLanguageStandard.Slang2026)]
    [InlineData("Glossy", Slang.SlangOptimizationLevel.Default, SlangLanguageStandard.Slang2026)]
    [InlineData("Layered", Slang.SlangOptimizationLevel.None, SlangLanguageStandard.Slang2026)]
    [InlineData("Layered", Slang.SlangOptimizationLevel.Default, SlangLanguageStandard.Slang2026)]
    [InlineData("Glossy", Slang.SlangOptimizationLevel.None, SlangLanguageStandard.Legacy)]
    public void Spirv_SingleResourceConformance_RefusesTheInvalidModule(
        string concreteType,
        Slang.SlangOptimizationLevel optimization,
        SlangLanguageStandard languageVersion)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(new SlangSessionDescription
        {
            Optimization = optimization,
            LanguageVersion = languageVersion,
        });
        using SlangProgram program = session.Compile(new SlangCompileRequest
        {
            ModuleName = "singleResourceConformance",
            Source = ShaderFixtures.InterfaceResourceSurfaceModule,
            TypeConformances = [new SlangTypeConformance(concreteType, "ISurface")],
        });

        SlangReflection reflection = program.Reflection;

        Assert.Equal(1, reflection.DescriptorSetCount);
        Assert.Equal(1, reflection.Bindings(0).Length);
        Assert.Equal(SlangBindingType.SLANG_BINDING_TYPE_CONSTANT_BUFFER, reflection.Bindings(0)[0].Type);

        AssertRefusedByTheGuard(program);

        // Nothing is kept on refusal: the second call generates and refuses again.
        AssertRefusedByTheGuard(program);
    }

    /// <summary>
    /// Two conformances of which any holds a resource: Slang diagnoses this one
    /// itself (#255).
    /// </summary>
    [Theory]
    [InlineData("Glossy", "Layered")]
    [InlineData("Glossy", "Matte")]
    public void Spirv_TwoConformancesWithAResource_ReportsE41014(string first, string second)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = session.Compile(new SlangCompileRequest
        {
            ModuleName = "twoResourceConformances",
            Source = ShaderFixtures.InterfaceResourceSurfaceModule,
            TypeConformances =
            [
                new SlangTypeConformance(first, "ISurface"),
                new SlangTypeConformance(second, "ISurface"),
            ],
        });

        var ex = Assert.Throws<SlangCompilationException>(() => program.Spirv(0).Length);

        _output.WriteLine(ex.Diagnostics);

        Assert.Contains("E41014", ex.Diagnostics, StringComparison.Ordinal);
    }

    /// <summary>
    /// Resource-carrying implementations that are declared and not conformed do
    /// not trip the guard.
    /// </summary>
    [Fact]
    public void Spirv_PlainConformanceNextToResourceImplementations_Emits()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = session.Compile(new SlangCompileRequest
        {
            ModuleName = "plainNextToResources",
            Source = ShaderFixtures.InterfaceResourceSurfaceModule,
            TypeConformances = [new SlangTypeConformance("Matte", "ISurface")],
        });

        Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(0)[0]);
    }

    /// <summary>
    /// The guard reads the emitted module, not the field list: resources that
    /// are never read are refused only while the cast survives (#255).
    /// </summary>
    [Fact]
    public void Spirv_UnreadResourceFields_AreRefusedOnlyWhenTheCastSurvives()
    {
        using var compiler = SlangCompiler.Create();

        var request = new SlangCompileRequest
        {
            ModuleName = "unreadResourceFields",
            Source = ShaderFixtures.InterfaceUnusedResourceModule,
            TypeConformances = [new SlangTypeConformance("Unused", "ISurface")],
        };

        using (SlangSession unoptimized = compiler.CreateSession(new SlangSessionDescription
        {
            Optimization = Slang.SlangOptimizationLevel.None,
        }))
        {
            using SlangProgram program = unoptimized.Compile(request);

            AssertRefusedByTheGuard(program);
        }

        using (SlangSession optimized = compiler.CreateSession(new SlangSessionDescription
        {
            Optimization = Slang.SlangOptimizationLevel.Default,
        }))
        {
            using SlangProgram program = optimized.Compile(request);

            Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(0)[0]);
        }
    }

    /// <summary>
    /// The concrete-type alternative: the emitted module binds exactly what
    /// reflection reports, and an unused conformance for the type does not trip
    /// the guard (#255).
    /// </summary>
    [Theory]
    [InlineData(ShaderFixtures.ConcreteGlossyBlockModule, "Glossy", 3)]
    [InlineData(ShaderFixtures.ConcreteLayeredBlockModule, "Layered", 5)]
    public void Spirv_ConcreteBlock_BindingsMatchReflection(string source, string concreteType, int bindingCount)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = session.Compile(new SlangCompileRequest
        {
            ModuleName = "concreteBlock",
            Source = source,
            TypeConformances = [new SlangTypeConformance(concreteType, "ISurface")],
        });

        AssertResourceBlockBindings(program, bindingCount);
    }

    /// <summary>
    /// The link-time-type alternative: the implementation is chosen by which
    /// module is composed, with no conformance, and its resources are ordinary
    /// bindings (#255).
    /// </summary>
    [Fact]
    public void Spirv_LinkTimeResourceType_BindingsMatchReflection()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangModule contract = session.LoadModuleFromSource(
            "surfaceContract", "surfaceContract.slang", ShaderFixtures.LinkTimeContractModule);
        using SlangModule consumer = session.LoadModuleFromSource(
            "surfaceConsumer", "surfaceConsumer.slang", ShaderFixtures.LinkTimeConsumerModule);
        using SlangModule implementation = session.LoadModuleFromSource(
            "surfaceImplementation", "surfaceImplementation.slang", ShaderFixtures.LinkTimeImplementationModule);
        using SlangEntryPoint fragment = consumer.DefinedEntryPoint(0);

        using SlangProgram program = session.CreateProgram()
            .Add(contract)
            .Add(consumer)
            .Add(implementation)
            .Add(fragment)
            .Link();

        AssertResourceBlockBindings(program, 3);
    }

    /// <summary>
    /// <c>dyn interface</c> is the shader-side way to fail at load, under both
    /// language versions (#255).
    /// </summary>
    [Theory]
    [InlineData(SlangLanguageStandard.Slang2026)]
    [InlineData(SlangLanguageStandard.Legacy)]
    public void LoadModule_DynInterfaceWithResourceMember_ReportsE33080(SlangLanguageStandard languageVersion)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(new SlangSessionDescription
        {
            LanguageVersion = languageVersion,
        });

        var ex = Assert.Throws<SlangCompilationException>(() => session.LoadModuleFromSource(
            "dynResource", "dynResource.slang", ShaderFixtures.DynInterfaceResourceModule));

        _output.WriteLine(ex.Diagnostics);

        Assert.Contains("E33080", ex.Diagnostics, StringComparison.Ordinal);
    }

    /// <summary>
    /// With <c>[anyValueSize(48)]</c> on the interface, the reflected size of the
    /// interface-typed block this test builds is the size the emitted module
    /// reads: 16 header bytes plus <c>N</c> (#255, design spec E7.1). The
    /// equality holds for this shape, not for every <c>N</c> and placement (spec
    /// E11).
    /// </summary>
    [Fact]
    public void Reflection_AnyValueSize_ReportsTheEmittedBlockSize()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = session.Compile(new SlangCompileRequest
        {
            ModuleName = "sizedPayload",
            Source = ShaderFixtures.SizedPayloadSurfaceModule,
            TypeConformances = [new SlangTypeConformance("Wide", "ISurface")],
        });

        SlangReflection reflection = program.Reflection;

        Assert.Equal(1, reflection.DescriptorSetCount);
        Assert.True(
            reflection.TryGetBufferLayout(reflection.SetIndex(0), reflection.Bindings(0)[0].Slot, out SlangBufferLayout? layout),
            "Reflection reported no buffer layout for the interface-typed block.");
        Assert.Equal(64u, layout.Size);

        List<(string StructName, string MemberName, uint Index, uint Offset)> offsets =
            SpirvDecorations.ReadMemberOffsets(program.Spirv(0));

        foreach ((string structName, string memberName, uint index, uint offset) in offsets)
        {
            _output.WriteLine($"{structName}.{memberName} [{index}] Offset={offset}");
        }

        uint payloadStart = Assert.Single(offsets, static m => m.StructName == "Tuple_std140" && m.Index == 2).Offset;
        uint lastPayloadWord = offsets.Where(static m => m.StructName == "_std140").Max(static m => m.Offset);

        Assert.Equal(16u, payloadStart);
        Assert.Equal(64u, payloadStart + lastPayloadWord + 4);
    }

    private void AssertRefusedByTheGuard(SlangProgram program)
    {
        var ex = Assert.Throws<SlangCompilationException>(() => program.Spirv(0).Length);

        _output.WriteLine(ex.Message);

        Assert.Contains("produced invalid SPIR-V", ex.Message, StringComparison.Ordinal);
        Assert.Contains("OpBitcast", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("E41014", ex.Diagnostics, StringComparison.Ordinal);
    }

    /// <summary>
    /// Asserts that the emitted module and reflection declare the same
    /// <paramref name="bindingCount"/> <c>(set, binding)</c> pairs, in both
    /// directions, and that they map to a uniform buffer, the textures and then
    /// the sampler.
    /// </summary>
    private void AssertResourceBlockBindings(SlangProgram program, int bindingCount)
    {
        var emitted = new List<(uint Set, uint Binding)>();

        foreach ((uint set, uint binding, string name) in SpirvDecorations.ReadDescriptorBindings(program.Spirv(0)))
        {
            _output.WriteLine($"SPIR-V set={set} binding={binding} '{name}'");
            emitted.Add((set, binding));
        }

        SlangReflection reflection = program.Reflection;
        var reflected = new List<(uint Set, uint Binding)>();

        for (int i = 0; i < reflection.DescriptorSetCount; i++)
        {
            foreach (SlangDescriptorBinding binding in reflection.Bindings(i))
            {
                reflected.Add((reflection.SetIndex(i), binding.Slot));
            }
        }

        // Both lists are ascending by (set, binding), so equality of the lists
        // is equality of the sets.
        Assert.Equal(bindingCount, emitted.Count);
        Assert.Equal(reflected, emitted);

        Assert.Equal(1, reflection.DescriptorSetCount);

        DescriptorBinding[] mapped = reflection.Bindings(0).MapBindings();

        Assert.Equal(bindingCount, mapped.Length);
        Assert.Equal(0u, mapped[0].Slot);
        Assert.Equal(VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, mapped[0].Type);

        for (int i = 1; i < bindingCount - 1; i++)
        {
            Assert.Equal((uint)i, mapped[i].Slot);
            Assert.Equal(VkDescriptorType.VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, mapped[i].Type);
        }

        Assert.Equal((uint)(bindingCount - 1), mapped[^1].Slot);
        Assert.Equal(VkDescriptorType.VK_DESCRIPTOR_TYPE_SAMPLER, mapped[^1].Type);
    }
}
