using Ahjo.Vulkan.Native;
using Ahjo.Vulkan.Slang.Internal;
using Ahjo.Vulkan.Slang.Native;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Issue #255: the descriptor set <c>DescriptorHandle</c> uses, read from the
/// emitted modules on request, and its mapping to descriptor bindings.
/// </summary>
/// <remarks>
/// Nothing here needs a Vulkan device. The binding numbers are what
/// <c>v2026.22</c> emits by default (design spec E13).
/// </remarks>
public sealed class SlangBindlessHeapTests
{
    /// <summary>
    /// Each kind of handle: the set, the binding and type, the stages, agreement
    /// with the emitted decorations, and the mapping.
    /// </summary>
    /// <param name="fields">The handle members of the block.</param>
    /// <param name="body">The compute body that uses them.</param>
    /// <param name="expected">
    /// <c>slot:type</c> pairs separated by <c>;</c>, in report order, the type
    /// without its <c>SLANG_BINDING_TYPE_</c> prefix.
    /// </param>
    [Theory]
    [InlineData(ShaderFixtures.HeapTextureFields, ShaderFixtures.HeapTextureBody, "0:SAMPLER;2:TEXTURE")]
    [InlineData("Sampler2D.Handle comb;", "gOut[0] += gH.comb.SampleLevel(float2(0.5), 0);", "1:COMBINED_TEXTURE_SAMPLER")]
    [InlineData("RWTexture2D<float4>.Handle rw;", "gOut[0] += gH.rw[id.xy];", "2:MUTABLE_TETURE")]
    [InlineData("StructuredBuffer<float4>.Handle sb;", "gOut[0] += gH.sb[id.x];", "2:RAW_BUFFER")]
    [InlineData("ConstantBuffer<Extra>.Handle cb;", "gOut[0] += gH.cb.v;", "2:CONSTANT_BUFFER")]
    [InlineData("Buffer<float4>.Handle tb;", "gOut[0] += gH.tb[id.x];", "2:TYPED_BUFFER")]
    [InlineData("RWBuffer<float4>.Handle rtb;", "gOut[0] += gH.rtb[id.x];", "2:MUTABLE_TYPED_BUFFER")]
    public void BindlessHeap_SingleKind_ReportsSlotAndType(string fields, string body, string expected)
    {
        using var compiler = SlangCompiler.Create();

        foreach (Slang.SlangOptimizationLevel optimization in new[]
        {
            Slang.SlangOptimizationLevel.None,
            Slang.SlangOptimizationLevel.Default,
        })
        {
            using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
            using SlangProgram program = Compile(session, ShaderFixtures.HeapCompute(fields, body));
            SlangReflection reflection = program.Reflection;

            Assert.True(reflection.TryGetBindlessHeap(out SlangBindlessHeap? heap));
            Assert.Equal(2u, heap.Set);

            SlangBindlessBinding[] entries = heap.Bindings.ToArray();

            Assert.Equal(expected, Describe(entries));
            Assert.All(entries, static b => Assert.Equal(ShaderStages.Compute, b.Stages));

            var emitted = new List<(uint Set, uint Binding)>();

            foreach ((uint set, uint binding, string _) in SpirvDecorations.ReadDescriptorBindings(program.Spirv(0)))
            {
                emitted.Add((set, binding));
            }

            var reflected = new HashSet<(uint Set, uint Binding)>();

            for (int i = 0; i < reflection.DescriptorSetCount; i++)
            {
                foreach (SlangDescriptorBinding binding in reflection.Bindings(i))
                {
                    reflected.Add((reflection.SetIndex(i), binding.Slot));
                }
            }

            Assert.All(
                emitted,
                at => Assert.True(
                    reflected.Contains(at) || (at.Set == heap.Set && entries.Any(b => b.Slot == at.Binding)),
                    $"({at.Set}, {at.Binding}) is in neither reflection nor the heap."));
            Assert.All(entries, b => Assert.Contains((heap.Set, b.Slot), emitted));

            DescriptorBinding[] mapped = heap.MapBindings(static _ => 16);

            Assert.Equal(entries.Length, mapped.Length);

            for (int i = 0; i < mapped.Length; i++)
            {
                Assert.Equal(entries[i].Slot, mapped[i].Slot);
                Assert.Equal(SlangVulkanMapping.MapBindingType(entries[i].Type), mapped[i].Type);
                Assert.Equal(16u, mapped[i].Count);
                Assert.Equal(ShaderStages.Compute, mapped[i].Stages);
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => heap.MapBindings(static _ => 0));
        }
    }

    /// <summary>
    /// Handles of several descriptor types share binding 2: the heap reports
    /// them, and the mapper refuses before asking for any capacity.
    /// </summary>
    [Fact]
    public void BindlessHeap_MixedTypesOnOneBinding_IsReportedAndRefusedByTheMapper()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, MixedHeap());

        Assert.True(program.Reflection.TryGetBindlessHeap(out SlangBindlessHeap? heap));
        Assert.Equal("0:SAMPLER;2:TEXTURE;2:RAW_BUFFER", Describe(heap.Bindings.ToArray()));

        int calls = 0;
        var refused = Assert.Throws<NotSupportedException>(() => heap.MapBindings(_ =>
        {
            calls++;

            return 16;
        }));

        Assert.Contains("VK_EXT_mutable_descriptor_type", refused.Message, StringComparison.Ordinal);
        Assert.Contains("VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE", refused.Message, StringComparison.Ordinal);
        Assert.Contains("VK_DESCRIPTOR_TYPE_STORAGE_BUFFER", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, calls);
    }

    /// <summary>
    /// No module declares a heap descriptor: no handle, an unread one, an
    /// acceleration-structure handle (a device address), and
    /// <c>spvDescriptorHeapEXT</c> (no descriptor set).
    /// </summary>
    [Theory]
    [InlineData("noHandle")]
    [InlineData("unread")]
    [InlineData("accelerationStructure")]
    [InlineData("descriptorHeapExt")]
    public void BindlessHeap_WithoutHeapDescriptors_ReturnsFalse(string which)
    {
        string source = which switch
        {
            "noHandle" => ShaderFixtures.HeapCompute("float4 x;", "gOut[0] = gH.x;"),
            "unread" => ShaderFixtures.HeapCompute("Texture2D.Handle tex; float4 x;", "gOut[0] = gH.x;"),
            "accelerationStructure" => ShaderFixtures.HeapCompute(
                "RaytracingAccelerationStructure.Handle as_;",
                "RayQuery<RAY_FLAG_NONE> q; RayDesc r; r.Origin = float3(0); r.Direction = float3(0, 0, 1); "
                + "r.TMin = 0; r.TMax = 1; q.TraceRayInline(gH.as_, RAY_FLAG_NONE, 0xff, r); q.Proceed(); "
                + "gOut[0] = float4(q.CommittedStatus());"),
            _ => MixedHeap(),
        };

        SlangSessionDescription description = which == "descriptorHeapExt"
            ? new SlangSessionDescription { Capabilities = [Utf8Name.FromLiteral("spvDescriptorHeapEXT"u8)] }
            : default;

        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(description);
        using SlangProgram program = Compile(session, source);

        Assert.False(program.Reflection.TryGetBindlessHeap(out SlangBindlessHeap? heap));
        Assert.Null(heap);
        Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(0)[0]);
    }

    /// <summary>
    /// Slang places the heap in a set the program does not declare, and the set
    /// counts reflection reports do not include it.
    /// </summary>
    [Theory]
    [InlineData(ShaderFixtures.HeapBesidePushConstantsOnly, 0u, 0u)]
    [InlineData(ShaderFixtures.HeapBesideExplicitSet, 1u, 6u)]
    [InlineData(ShaderFixtures.HeapBesideThreeBlocks, 3u, 3u)]
    public void BindlessHeap_SetFollowsTheDeclaredSets(string source, uint set, uint slotCount)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, source);

        Assert.True(program.Reflection.TryGetBindlessHeap(out SlangBindlessHeap? heap));
        Assert.Equal(set, heap.Set);
        Assert.Equal(slotCount, program.Reflection.SetLayoutSlotCount);
    }

    /// <summary>
    /// A heap entry's stages are those of the modules that declare it, in both
    /// attribution modes.
    /// </summary>
    [Theory]
    [InlineData(SlangStageAttribution.ProgramStageUnion)]
    [InlineData(SlangStageAttribution.PerEntryPointUsage)]
    public void BindlessHeap_StagesComeFromTheModulesThatDeclareIt(SlangStageAttribution attribution)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, ShaderFixtures.HeapSampledInOneStage);

        Assert.True(program.GetReflection(attribution).TryGetBindlessHeap(out SlangBindlessHeap? heap));
        Assert.NotEmpty(heap.Bindings.ToArray());
        Assert.All(heap.Bindings.ToArray(), static b => Assert.Equal(ShaderStages.Fragment, b.Stages));
    }

    /// <summary>
    /// A handle built from raw bits is in no declared layout, and the heap is
    /// still found.
    /// </summary>
    [Fact]
    public void BindlessHeap_HandleBuiltFromBits_IsReported()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, ShaderFixtures.HeapHandleFromBits);

        Assert.True(program.Reflection.TryGetBindlessHeap(out _));
    }

    /// <summary>
    /// An entry point that cannot generate makes the heap unanswerable, every
    /// time, while ordinary reflection still answers.
    /// </summary>
    [Fact]
    public void BindlessHeap_WhenCodegenFails_Throws()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, ShaderFixtures.InterfaceSurfaceModule);
        SlangReflection reflection = program.Reflection;

        Assert.Throws<SlangCompilationException>(() => reflection.TryGetBindlessHeap(out _));
        Assert.Throws<SlangCompilationException>(() => reflection.TryGetBindlessHeap(out _));
        Assert.True(reflection.DescriptorSetCount > 0);
    }

    /// <summary>
    /// Handles are a way to give an implementation resources: behind a sized
    /// interface the block layout is reported, the heap holds the descriptors and
    /// the module generates.
    /// </summary>
    [Fact]
    public void BindlessHeap_HandlesBehindAnAnnotatedInterface()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session, ShaderFixtures.HandleSurfaceModule, new SlangTypeConformance("Handled", "ISurface"));
        SlangReflection reflection = program.Reflection;

        Assert.True(reflection.TryGetBufferLayout(reflection.SetIndex(0), 0, out SlangBufferLayout? layout));
        Assert.Equal(48u, layout.Size);
        Assert.True(reflection.TryGetBindlessHeap(out SlangBindlessHeap? heap));
        Assert.Equal("0:SAMPLER;2:TEXTURE", Describe(heap.Bindings.ToArray()));
        Assert.All(heap.Bindings.ToArray(), static b => Assert.Equal(ShaderStages.Fragment, b.Stages));
        Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(0)[0]);
    }

    /// <summary>
    /// The heap takes a set that no entry-point parameter uses either.
    /// </summary>
    [Fact]
    public void BindlessHeap_BesideEntryPointResources_UsesAFreeSet()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, ShaderFixtures.HeapBesideEntryPointResources);
        SlangReflection reflection = program.Reflection;

        Assert.True(reflection.TryGetBindlessHeap(out SlangBindlessHeap? heap));
        Assert.Equal(3u, heap.Set);

        var sets = new List<uint>();

        for (int i = 0; i < reflection.DescriptorSetCount; i++)
        {
            sets.Add(reflection.SetIndex(i));
        }

        Assert.Equal([0u, 1u, 2u], sets);
    }

    /// <summary>
    /// The heap is read from the generated modules, so it is answered for a
    /// program in which <c>Spirv</c> refuses entry points for disagreeing about a
    /// layout.
    /// </summary>
    [Fact]
    public void BindlessHeap_IsAnsweredWhenStagesAreRefused()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session,
            ShaderFixtures.DisagreeingStagesWithHandles,
            new SlangTypeConformance("Small", "ISurface"));

        Assert.True(program.Reflection.TryGetBindlessHeap(out SlangBindlessHeap? heap));
        Assert.Equal(2, heap.Bindings.Length);
        Assert.All(heap.Bindings.ToArray(), static b => Assert.Equal(ShaderStages.Fragment, b.Stages));
        Assert.Throws<SlangCompilationException>(() => program.Spirv(0).Length);
    }

    /// <summary>
    /// A disposed program throws even after the answer was cached.
    /// </summary>
    [Fact]
    public void BindlessHeap_AfterDispose_Throws()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        SlangProgram program = Compile(session, ShaderFixtures.HeapHandleFromBits);
        SlangReflection reflection = program.Reflection;

        Assert.True(reflection.TryGetBindlessHeap(out _));

        program.Dispose();

        Assert.Throws<ObjectDisposedException>(() => reflection.TryGetBindlessHeap(out _));
    }

    // Ids: 1 float, 2 the pointee, 3 the pointer, 10 the variable.
    [Theory]
    [InlineData("collected")]
    [InlineData("otherSet")]
    [InlineData("imageSampledZero")]
    [InlineData("truncated")]
    public void DescriptorHeap_UnitCases(string which)
    {
        const uint Set = 2;
        var words = new List<uint> { ShaderFixtures.SpirvMagic, 0x00010500, 0, 100, 0 };

        void Add(params uint[] instruction)
        {
            words.Add(((uint)instruction.Length << 16) | instruction[0]);
            words.AddRange(instruction[1..]);
        }

        Add(71, 10, 34, which == "otherSet" ? Set - 1 : Set); // OpDecorate DescriptorSet
        Add(71, 10, 33, 0); // OpDecorate Binding

        if (which == "imageSampledZero")
        {
            Add(22, 1, 32); // OpTypeFloat
            Add(25, 2, 1, 1, 0, 0, 0, 0, 0); // OpTypeImage, Sampled = 0
        }
        else
        {
            Add(26, 2); // OpTypeSampler
        }

        Add(32, 3, 0, 2); // OpTypePointer UniformConstant
        Add(59, 3, 10, 0); // OpVariable

        // Cut inside the first instruction, which then claims more words than
        // there are.
        uint[] module = which == "truncated" ? [.. words.Take(8)] : [.. words];
        var found = new SortedDictionary<(uint Slot, SlangBindingType Type), ShaderStages>();

        if (which == "imageSampledZero")
        {
            var refused = Assert.Throws<NotSupportedException>(
                () => SlangDescriptorHeap.Collect(module, Set, ShaderStages.Compute, found));

            Assert.Contains("%10", refused.Message, StringComparison.Ordinal);

            return;
        }

        SlangDescriptorHeap.Collect(module, Set, ShaderStages.Compute, found);

        if (which == "collected")
        {
            ((uint Slot, SlangBindingType Type) key, ShaderStages stages) = Assert.Single(found);

            Assert.Equal((0u, SlangBindingType.SLANG_BINDING_TYPE_SAMPLER), key);
            Assert.Equal(ShaderStages.Compute, stages);
        }
        else
        {
            Assert.Empty(found);
        }
    }

    /// <summary>A texture, a sampler and a structured-buffer handle.</summary>
    private static string MixedHeap()
        => ShaderFixtures.HeapCompute(
            ShaderFixtures.HeapTextureFields + " StructuredBuffer<float4>.Handle sb;",
            ShaderFixtures.HeapTextureBody + " gOut[0] += gH.sb[id.x];");

    private static string Describe(SlangBindlessBinding[] bindings)
        => string.Join(
            ";",
            bindings.Select(static b =>
                $"{b.Slot}:{b.Type.ToString().Replace("SLANG_BINDING_TYPE_", string.Empty, StringComparison.Ordinal)}"));

    private static SlangProgram Compile(
        SlangSession session,
        string source,
        params SlangTypeConformance[] conformances)
        => session.Compile(new SlangCompileRequest
        {
            ModuleName = "bindlessHeap",
            Source = source,
            TypeConformances = conformances,
        });
}
