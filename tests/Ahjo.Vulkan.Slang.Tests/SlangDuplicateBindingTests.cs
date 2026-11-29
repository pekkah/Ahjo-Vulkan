using Ahjo.Vulkan.Native;
using Ahjo.Vulkan.Slang.Native;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Issue #255: declarations that share one <c>(set, binding)</c>. Matching ones
/// are one entry. The others are reported apart; the mapper merges those of one
/// descriptor type and refuses the rest.
/// </summary>
/// <remarks>Nothing here needs a Vulkan device.</remarks>
public sealed class SlangDuplicateBindingTests
{
    private const string B00 = "[[vk::binding(0, 0)]] ";
    private const string B01 = "[[vk::binding(0, 1)]] ";

    private readonly ITestOutputHelper _output;

    public SlangDuplicateBindingTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Declarations that match are one entry, at both optimization levels and in
    /// both attribution modes, and agree with every module. The first row is the
    /// case the review of the pull request reported.
    /// </summary>
    [Theory]
    [InlineData("entryBoth", 0u, 0u, "cam", true)]
    [InlineData("entryBothOtherName", 0u, 0u, "cam", true)]
    [InlineData("globalAndEntry", 1u, 0u, "gCam", true)]
    [InlineData("globalAndGlobal", 1u, 0u, "gA", true)]
    [InlineData("threeGlobals", 1u, 0u, "gA", true)]
    [InlineData("textureElementTypes", 0u, 0u, "t", false)]
    [InlineData("structuredSameElement", 0u, 0u, "a", true)]
    [InlineData("byteBuffers", 0u, 0u, "a", false)]
    [InlineData("typedElementTypes", 0u, 0u, "a", false)]
    [InlineData("genericSameArguments", 1u, 0u, "a", true)]
    [InlineData("entryBlocks", 1u, 0u, "m", true)]
    [InlineData("entryBlocks", 1u, 1u, "t", false)]
    public void Reflection_DeclarationsThatMatch_AreOneBinding(string which, uint set, uint slot, string name, bool hasLayout)
    {
        string source = Matching(which);

        using var compiler = SlangCompiler.Create();

        foreach (SlangOptimizationLevel optimization in new[] { SlangOptimizationLevel.None, SlangOptimizationLevel.Default })
        {
            using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
            using SlangProgram program = Compile(session, source);

            foreach (SlangStageAttribution attribution in new[] { SlangStageAttribution.ProgramStageUnion, SlangStageAttribution.PerEntryPointUsage })
            {
                SlangReflection reflection = program.GetReflection(attribution);

                Assert.True(reflection.TryGetSet(set, out ReadOnlySpan<SlangDescriptorBinding> bindings));

                SlangDescriptorBinding found = Assert.Single(bindings.ToArray(), b => b.Slot == slot);

                Assert.Equal(name, found.Name);
                Assert.Equal(hasLayout, reflection.TryGetBufferLayout(set, slot, out SlangBufferLayout? layout));

                if (hasLayout)
                {
                    Assert.Equal(name, layout!.Name);
                }

                for (int e = 0; e < program.EntryPointCount; e++)
                {
                    ReadOnlySpan<uint> words = program.Spirv(e);

                    foreach ((uint s, uint b, string _) in SpirvDecorations.ReadDescriptorBindings(words))
                    {
                        Assert.True(reflection.TryGetSet(s, out ReadOnlySpan<SlangDescriptorBinding> declared));

                        SlangDescriptorBinding match = Assert.Single(declared.ToArray(), d => d.Slot == b);

                        Assert.Equal(
                            SpirvDecorations.ReadDescriptorType(words, s, b),
                            SlangVulkanMapping.MapBindingType(match.Type));
                        Assert.True((match.Stages & program.EntryPoint(e).Stage) != 0);
                    }
                }

                for (int i = 0; i < reflection.DescriptorSetCount; i++)
                {
                    DescriptorBinding[] mapped = reflection.Bindings(i).MapBindings(static _ => 16u);

                    Assert.Equal(mapped.Length, mapped.Select(static m => m.Slot).Distinct().Count());
                }

                if (which.StartsWith("entry", StringComparison.Ordinal))
                {
                    Assert.Equal(ShaderStages.Vertex | ShaderStages.Fragment, found.Stages);
                }
            }
        }
    }

    /// <summary>The merged image format is kept only when the declarations agree.</summary>
    [Theory]
    [InlineData("r32f", "rgba16f", SlangImageFormat.SLANG_IMAGE_FORMAT_unknown)]
    [InlineData("rgba16f", "rgba16f", SlangImageFormat.SLANG_IMAGE_FORMAT_rgba16f)]
    public void Reflection_MergedImages_KeepOnlyAnAgreedFormat(string first, string second, SlangImageFormat expected)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session,
            ShaderFixtures.SharedCompute(
                B00 + $"[[vk::image_format(\"{first}\")]] RWTexture2D<float4> a[];\n"
                + B00 + $"[[vk::image_format(\"{second}\")]] RWTexture2D<float4> b[];",
                "a[id.x][id.xy] = 1; b[id.y][id.xy] = 1; gOut[id.x] = 0;"));

        Assert.True(program.Reflection.TryGetSet(0, out ReadOnlySpan<SlangDescriptorBinding> bindings));
        Assert.Equal(expected, Assert.Single(bindings.ToArray()).ImageFormat);
    }

    /// <summary>
    /// Declarations that differ for Slang and share a descriptor type stay two
    /// entries, and map to one binding with the largest count.
    /// </summary>
    /// <param name="which">The program.</param>
    /// <param name="set">The shared set.</param>
    /// <param name="names">The two names, in declaration order.</param>
    /// <param name="layout">
    /// <c>"refused"</c>, <c>"reported"</c> or <c>"none"</c>: what
    /// <c>TryGetBufferLayout</c> does at the slot.
    /// </param>
    /// <param name="type">The mapped descriptor type.</param>
    /// <param name="count">The mapped count, with a capacity of 16.</param>
    [Theory]
    [InlineData("otherStructs", 1u, "gA gB", "refused", VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1u)]
    [InlineData("entryOtherStructs", 0u, "a b", "refused", VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1u)]
    [InlineData("twinStructs", 1u, "a c", "refused", VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1u)]
    [InlineData("genericOtherArguments", 1u, "a b", "refused", VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1u)]
    [InlineData("structuredElementTypes", 0u, "a b", "refused", VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 16u)]
    [InlineData("scalarElementTypes", 0u, "a b", "refused", VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 16u)]
    [InlineData("byteAndStructured", 0u, "a b", "refused", VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 16u)]
    [InlineData("dataLayouts", 1u, "x y", "refused", VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 1u)]
    [InlineData("readAndReadWrite", 0u, "a b", "reported", VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 16u)]
    [InlineData("arrayCounts", 1u, "a b", "reported", VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, 3u)]
    [InlineData("textureCounts", 0u, "a b", "none", VkDescriptorType.VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE, 16u)]
    [InlineData("twoKernels", 0u, "a b", "refused", VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_BUFFER, 1u)]
    public void MapBindings_DeclarationsOfOneDescriptorType_AreOneBinding(
        string which, uint set, string names, string layout, VkDescriptorType type, uint count)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, Differing(which));

        AssertShared(program.Reflection, set, names, layout);

        Assert.True(program.Reflection.TryGetSet(set, out ReadOnlySpan<SlangDescriptorBinding> bindings));

        DescriptorBinding mapped = Assert.Single(bindings.MapBindings(static _ => 16u), static m => m.Slot == 0);

        Assert.Equal(type, mapped.Type);
        Assert.Equal(count, mapped.Count);
        Assert.Equal(bindings.ToArray().Where(static b => b.Slot == 0).Aggregate(ShaderStages.None, static (s, b) => s | b.Stages), mapped.Stages);
        Assert.Equal(default, mapped.BindingFlags);
    }

    /// <summary>
    /// Two imported modules that each declare their own struct of one name: the
    /// layout cannot be reported, and the binding maps.
    /// </summary>
    [Fact]
    public void MapBindings_SameNamedStructsFromTwoModules_AreOneBinding()
    {
        const string Vertex = "struct Cam { float4 eye; }; [shader(\"vertex\")] float4 vertexMain([[vk::binding(0, 0)]] uniform ConstantBuffer<Cam> cam) : SV_Position { return cam.eye; }";
        const string Fragment = "struct Cam { float4 eye; }; [shader(\"fragment\")] float4 fragmentMain([[vk::binding(0, 0)]] uniform ConstantBuffer<Cam> view) : SV_Target { return view.eye; }";

        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangModule first = session.LoadModuleFromSource("camVertex", "camVertex.slang", Vertex);
        using SlangModule second = session.LoadModuleFromSource("camFragment", "camFragment.slang", Fragment);
        using SlangEntryPoint vertex = first.FindEntryPoint("vertexMain", ShaderStages.Vertex);
        using SlangEntryPoint fragment = second.FindEntryPoint("fragmentMain", ShaderStages.Fragment);
        using SlangProgram program = session.CreateProgram().Add(first).Add(second).Add(vertex).Add(fragment).Link();

        AssertShared(program.Reflection, 0, "cam view", "refused");

        DescriptorBinding mapped = Assert.Single(program.Reflection.Bindings(0).MapBindings());

        Assert.Equal(VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER, mapped.Type);
        Assert.Equal(ShaderStages.Vertex | ShaderStages.Fragment, mapped.Stages);
    }

    /// <summary>
    /// Declarations of two descriptor types are refused by both batch mappers
    /// before a capacity is asked for.
    /// </summary>
    [Theory]
    [InlineData("globalAndEntryTexture", 1u, "gCam t", "refused", "UNIFORM_BUFFER", "SAMPLED_IMAGE")]
    [InlineData("textureAndSampler", 0u, "t s", "none", "SAMPLED_IMAGE", "SAMPLER")]
    [InlineData("textureAndImage", 0u, "t r", "none", "SAMPLED_IMAGE", "STORAGE_IMAGE")]
    public void MapBindings_DeclarationsOfTwoDescriptorTypes_AreRefused(
        string which, uint set, string names, string layout, string first, string second)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, Differing(which));

        AssertShared(program.Reflection, set, names, layout);

        Assert.True(program.Reflection.TryGetSet(set, out ReadOnlySpan<SlangDescriptorBinding> bindings));

        SlangDescriptorBinding[] shared = bindings.ToArray();
        var batch = Assert.Throws<NotSupportedException>(() => ((ReadOnlySpan<SlangDescriptorBinding>)shared).MapBindings());
        int asked = 0;
        var sized = Assert.Throws<NotSupportedException>(
            () => ((ReadOnlySpan<SlangDescriptorBinding>)shared).MapBindings(_ => (uint)++asked));

        _output.WriteLine(batch.Message);

        Assert.Equal(batch.Message, sized.Message);
        Assert.Equal(0, asked);

        foreach (string expected in new[] { $"'{names.Split(' ')[0]}'", $"'{names.Split(' ')[1]}'", $"VK_DESCRIPTOR_TYPE_{first}", $"VK_DESCRIPTOR_TYPE_{second}" })
        {
            Assert.Contains(expected, batch.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The count of a shared binding: the largest fixed count, raised to the
    /// capacity where an entry has no count. The capacity is asked once, about the
    /// first such entry.
    /// </summary>
    [Theory]
    [InlineData("4 u", 2u, 4u, "b1")]
    [InlineData("4 u", 9u, 9u, "b1")]
    [InlineData("u 4", 9u, 9u, "b0")]
    [InlineData("u u", 7u, 7u, "b0")]
    [InlineData("u ?", 7u, 7u, "b0")]
    [InlineData("? 3 u", 2u, 3u, "b0")]
    [InlineData("2 5 3", 0u, 5u, "")]
    [InlineData("0 u", 6u, 6u, "b1")]
    [InlineData("0 3", 0u, 3u, "")]
    public void MapBindings_ASharedBinding_TakesTheLargestCount(string counts, uint capacity, uint expected, string asked)
    {
        SlangDescriptorBinding[] entries = Entries(counts);
        var questions = new List<string>();

        DescriptorBinding[] mapped = ((ReadOnlySpan<SlangDescriptorBinding>)entries).MapBindings(b =>
        {
            questions.Add(b.Name);

            return capacity;
        });

        DescriptorBinding only = Assert.Single(mapped);

        Assert.Equal(expected, only.Count);
        Assert.Equal(asked, string.Join(' ', questions));

        // Every non-zero entry's stage, and nothing from a zero-length one.
        Assert.Equal(
            entries.Where(static e => !e.Count.IsZero).Aggregate(ShaderStages.None, static (s, e) => s | e.Stages),
            only.Stages);
    }

    /// <summary>Without a capacity, an unsized entry refuses the binding.</summary>
    [Fact]
    public void MapBindings_ASharedBindingWithAnUnsizedEntry_NeedsACapacity()
    {
        SlangDescriptorBinding[] entries = Entries("4 u");

        var refused = Assert.Throws<NotSupportedException>(() => ((ReadOnlySpan<SlangDescriptorBinding>)entries).MapBindings());

        Assert.Contains("'b1'", refused.Message, StringComparison.Ordinal);
        Assert.Contains("unbounded", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A capacity of zero is refused even where a sibling has a count.</summary>
    [Fact]
    public void MapBindings_ACapacityOfZero_IsRefused()
    {
        SlangDescriptorBinding[] entries = Entries("4 u");

        Assert.Throws<ArgumentOutOfRangeException>(
            () => ((ReadOnlySpan<SlangDescriptorBinding>)entries).MapBindings(static _ => 0u));
    }

    /// <summary>
    /// The span need not be sorted: bindings come out in order of first
    /// appearance, and a later type conflict is found before any capacity
    /// question.
    /// </summary>
    [Fact]
    public void MapBindings_AnUnsortedSpan_IsGroupedByBinding()
    {
        static SlangDescriptorBinding Entry(uint slot, SlangDescriptorCount count, SlangBindingType type, ShaderStages stages)
            => new() { Slot = slot, Name = $"s{slot}", Count = count, Type = type, Stages = stages };

        const SlangBindingType Raw = SlangBindingType.SLANG_BINDING_TYPE_RAW_BUFFER;
        const SlangBindingType MutableRaw = SlangBindingType.SLANG_BINDING_TYPE_MUTABLE_RAW_BUFFER;

        SlangDescriptorBinding[] entries =
        [
            Entry(3, SlangDescriptorCount.Fixed(1), Raw, ShaderStages.Vertex),
            Entry(1, SlangDescriptorCount.Fixed(2), Raw, ShaderStages.Fragment),
            Entry(3, SlangDescriptorCount.Fixed(6), MutableRaw, ShaderStages.Fragment),
        ];

        DescriptorBinding[] mapped = ((ReadOnlySpan<SlangDescriptorBinding>)entries).MapBindings();

        Assert.Equal([3u, 1u], mapped.Select(static m => m.Slot));
        Assert.Equal([6u, 2u], mapped.Select(static m => m.Count));
        Assert.Equal(ShaderStages.Vertex | ShaderStages.Fragment, mapped[0].Stages);

        SlangDescriptorBinding[] conflicting =
        [
            Entry(0, SlangDescriptorCount.Unbounded, Raw, ShaderStages.Compute),
            Entry(1, SlangDescriptorCount.Fixed(1), Raw, ShaderStages.Compute),
            Entry(1, SlangDescriptorCount.Fixed(1), SlangBindingType.SLANG_BINDING_TYPE_SAMPLER, ShaderStages.Compute),
        ];
        int asked = 0;

        Assert.Throws<NotSupportedException>(
            () => ((ReadOnlySpan<SlangDescriptorBinding>)conflicting).MapBindings(_ => (uint)++asked));
        Assert.Equal(0, asked);
    }

    /// <summary>
    /// Entries at binding 0 named <c>b0</c>, <c>b1</c>, …: a number is a fixed
    /// count, <c>u</c> unbounded, <c>?</c> unknown. Each has its own stage.
    /// </summary>
    private static SlangDescriptorBinding[] Entries(string counts)
    {
        ShaderStages[] stages = [ShaderStages.Vertex, ShaderStages.Fragment, ShaderStages.Compute];

        return
        [
            .. counts.Split(' ').Select((count, i) => new SlangDescriptorBinding
            {
                Slot = 0,
                Name = $"b{i}",
                Type = SlangBindingType.SLANG_BINDING_TYPE_TEXTURE,
                Count = count switch
                {
                    "u" => SlangDescriptorCount.Unbounded,
                    "?" => SlangDescriptorCount.Unknown,
                    _ => SlangDescriptorCount.Fixed(uint.Parse(count, System.Globalization.CultureInfo.InvariantCulture)),
                },
                Stages = stages[i],
            }),
        ];
    }

    private static void AssertShared(SlangReflection reflection, uint set, string names, string layout)
    {
        Assert.True(reflection.TryGetSet(set, out ReadOnlySpan<SlangDescriptorBinding> bindings));
        Assert.Equal(names.Split(' '), bindings.ToArray().Where(static b => b.Slot == 0).Select(static b => b.Name));

        switch (layout)
        {
            case "refused":
                var refused = Assert.Throws<NotSupportedException>(() => reflection.TryGetBufferLayout(set, 0, out _));

                Assert.Contains("different buffer element types", refused.Message, StringComparison.Ordinal);

                break;

            case "reported":
                Assert.True(reflection.TryGetBufferLayout(set, 0, out SlangBufferLayout? reported));
                Assert.Equal(names.Split(' ')[0], reported.Name);

                break;

            default:
                Assert.False(reflection.TryGetBufferLayout(set, 0, out _));

                break;
        }
    }

    /// <summary>A zero-length array is no descriptor, so it shares a slot freely.</summary>
    [Fact]
    public void Reflection_AZeroLengthArray_DoesNotConflict()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session,
            ShaderFixtures.SharedCompute(B01 + "Texture2D z[0];\n" + B01 + "ConstantBuffer<A> o;", "gOut[id.x] = o.v;"));

        Assert.True(program.Reflection.TryGetSet(1, out ReadOnlySpan<SlangDescriptorBinding> bindings));
        Assert.Equal(["z", "o"], bindings.ToArray().Select(static b => b.Name));
        Assert.Single(bindings.MapBindings());
        Assert.True(program.Reflection.TryGetBufferLayout(1, 0, out SlangBufferLayout? layout));
        Assert.Equal("o", layout.Name);
    }

    private static string Matching(string which)
    {
        const string Camera = B00 + "uniform ConstantBuffer<Cam> cam";

        return which switch
        {
            "entryBoth" => ShaderFixtures.SharedGraphics("", ", " + Camera, "mul(cam.vp, float4(p, 1))", ", " + Camera, "cam.eye"),
            "entryBothOtherName" => ShaderFixtures.SharedGraphics("", ", " + Camera, "mul(cam.vp, float4(p, 1))", ", " + B00 + "uniform ConstantBuffer<Cam> view", "view.eye"),
            "globalAndEntry" => ShaderFixtures.SharedGraphics(B01 + "ConstantBuffer<Cam> gCam;", "", "mul(gCam.vp, float4(p, 1))", ", " + B01 + "uniform ConstantBuffer<Cam> cam", "cam.eye"),
            "globalAndGlobal" => ShaderFixtures.SharedCompute(B01 + "ConstantBuffer<A> gA;\n" + B01 + "ConstantBuffer<A> gB;", "gOut[id.x] = gA.v + gB.v;"),
            "threeGlobals" => ShaderFixtures.SharedCompute(B01 + "ConstantBuffer<A> gA;\n" + B01 + "ConstantBuffer<A> gB;\n" + B00 + "ConstantBuffer<A> gC;", "gOut[id.x] = gA.v + gB.v + gC.v;"),
            "textureElementTypes" => ShaderFixtures.SharedCompute(B00 + "Texture2D<float4> t[];\n" + B00 + "Texture2D<uint4> u[];\n" + B00 + "TextureCube<float4> c[];", "uint w, h; c[id.x].GetDimensions(w, h); gOut[id.x] = t[id.x].Load(int3(0)) + float4(u[id.y].Load(int3(0))) + float(w);"),
            "structuredSameElement" => ShaderFixtures.SharedCompute(B00 + "StructuredBuffer<A> a[];\n" + B00 + "StructuredBuffer<A> b[];", "gOut[id.x] = a[id.x][0].v + b[id.y][0].v;"),
            "byteBuffers" => ShaderFixtures.SharedCompute(B00 + "ByteAddressBuffer a[];\n" + B00 + "ByteAddressBuffer b[];", "gOut[id.x] = a[id.x].Load<float4>(0) + b[id.y].Load<float4>(0);"),
            "typedElementTypes" => ShaderFixtures.SharedCompute(B00 + "Buffer<float4> a[];\n" + B00 + "Buffer<uint4> b[];", "gOut[id.x] = a[id.x][0] + float4(b[id.y][0]);"),
            "genericSameArguments" => ShaderFixtures.SharedCompute(B01 + "ConstantBuffer<Wrap<float4>> a;\n" + B01 + "ConstantBuffer<Wrap<float4>> b;", "gOut[id.x] = a.value + b.value;"),
            "entryBlocks" => ShaderFixtures.SharedGraphics("struct M { float4 v; Texture2D t; };", ", " + B01 + "uniform ParameterBlock<M> m", "m.v + float4(p, 1) + m.t.Load(int3(0))", ", " + B01 + "uniform ParameterBlock<M> m", "m.v + m.t.Load(int3(0))"),
            _ => throw new ArgumentOutOfRangeException(nameof(which), which, "No such program."),
        };
    }

    private static string Differing(string which)
    {
        static string Two(string at, string a, string b, string body)
            => ShaderFixtures.SharedCompute(at + a + ";\n" + at + b + ";", body);

        return which switch
        {
            "otherStructs" => Two(B01, "ConstantBuffer<A> gA", "ConstantBuffer<B> gB", "gOut[id.x] = gA.v + gB.w;"),
            "entryOtherStructs" => ShaderFixtures.SharedGraphics("", ", " + B00 + "uniform ConstantBuffer<A> a", "a.v + float4(p, 1)", ", " + B00 + "uniform ConstantBuffer<B> b", "b.w"),
            "globalAndEntryTexture" => ShaderFixtures.SharedGraphics(B01 + "ConstantBuffer<Cam> gCam;", "", "mul(gCam.vp, float4(p, 1))", ", " + B01 + "uniform Texture2D t", "t.Load(int3(0))"),
            "twinStructs" => ShaderFixtures.SharedCompute("struct C { float4 v; };\n" + B01 + "ConstantBuffer<A> a;\n" + B01 + "ConstantBuffer<C> c;", "gOut[id.x] = a.v + c.v;"),
            "genericOtherArguments" => Two(B01, "ConstantBuffer<Wrap<float4>> a", "ConstantBuffer<Wrap<uint4>> b", "gOut[id.x] = a.value + float4(b.value);"),
            "structuredElementTypes" => Two(B00, "StructuredBuffer<A> a[]", "StructuredBuffer<B> b[]", "gOut[id.x] = a[id.x][0].v + b[id.y][0].w;"),
            "scalarElementTypes" => Two(B00, "StructuredBuffer<float4> a[]", "StructuredBuffer<uint4> b[]", "gOut[id.x] = a[id.x][0] + float4(b[id.y][0]);"),
            "byteAndStructured" => Two(B00, "ByteAddressBuffer a[]", "StructuredBuffer<A> b[]", "gOut[id.x] = a[id.x].Load<float4>(0) + b[id.y][0].v;"),
            "dataLayouts" => ShaderFixtures.SharedCompute("struct P { float a; float3 b; float c; };\n" + B01 + "ConstantBuffer<P> x;\n" + B01 + "ConstantBuffer<P, ScalarDataLayout> y;", "gOut[id.x] = x.b.x + y.b.y;"),
            "readAndReadWrite" => Two(B00, "StructuredBuffer<A> a[]", "RWStructuredBuffer<A> b[]", "gOut[id.x] = a[id.x][0].v; b[id.y][0].v = gOut[id.x];"),
            "arrayCounts" => Two(B01, "ConstantBuffer<A> a[2]", "ConstantBuffer<A> b[3]", "gOut[id.x] = a[1].v + b[2].v;"),
            "textureAndSampler" => Two(B00, "Texture2D<float4> t", "SamplerState s", "gOut[id.x] = t.SampleLevel(s, float2(0), 0);"),
            "textureAndImage" => Two(B00, "Texture2D<float4> t", "RWTexture2D<float4> r", "r[id.xy] = t.Load(int3(0)); gOut[id.x] = 0;"),
            "textureCounts" => Two(B00, "Texture2D<float4> a[4]", "Texture2D<float4> b[]", "gOut[id.x] = a[1].Load(int3(0)) + b[id.y].Load(int3(0));"),
            "twoKernels" => "struct A { float4 v; }; struct B { float2 a; float2 b; float4 w; };\n"
                + B00 + "RWStructuredBuffer<A> a;\n" + B00 + "RWStructuredBuffer<B> b;\n"
                + "[shader(\"compute\")] [numthreads(1,1,1)] void first(uint3 id : SV_DispatchThreadID) { a[id.x].v = 1; }\n"
                + "[shader(\"compute\")] [numthreads(1,1,1)] void second(uint3 id : SV_DispatchThreadID) { b[id.x].w = 1; }\n",
            _ => throw new ArgumentOutOfRangeException(nameof(which), which, "No such program."),
        };
    }

    private static SlangProgram Compile(SlangSession session, string source)
        => session.Compile(new SlangCompileRequest { ModuleName = "sharedBinding", Source = source });
}
