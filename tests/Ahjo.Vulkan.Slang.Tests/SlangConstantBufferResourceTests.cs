using System.Globalization;

using Ahjo.Vulkan.Native;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Issue #255: the resources a <c>ConstantBuffer&lt;T&gt;</c>'s element declares,
/// asserted against the decorations in the emitted SPIR-V.
/// </summary>
/// <remarks>Nothing here needs a Vulkan device.</remarks>
public sealed class SlangConstantBufferResourceTests
{
    private const string At3 = "[[vk::binding(0, 3)]] ";

    private readonly ITestOutputHelper _output;

    public SlangConstantBufferResourceTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// Every descriptor of the program is reported once, at the emitted position
    /// and under its own name.
    /// </summary>
    /// <param name="which">The program.</param>
    /// <param name="expected"><c>name set binding</c> triples, all of them.</param>
    [Theory]
    [InlineData("global", "cb 0 0;t 0 1;s 0 2")]
    [InlineData("entry", "cb 0 0;t 0 1;s 0 2")]
    [InlineData("globalResourcesOnly", "t 0 0;s 0 1")]
    [InlineData("entryResourcesOnly", "t 0 0;s 0 1")]
    [InlineData("entryAfterGlobals", "g0 0 0;g1 0 1;cb 0 2;t 0 3;s 0 4")]
    [InlineData("entryResourcesOnlyAfterGlobals", "g0 0 0;g1 0 1;t 0 2;s 0 3")]
    [InlineData("entryBlock", "g0 0 0;g1 0 1;pq 1 0;inner 1 1;t 1 2;s 1 3")]
    [InlineData("resourcesOnlyNested", "t 0 0;s 0 1;t 0 2;s 0 3")]
    [InlineData("nested", "n 0 0;inner 0 1;t 0 2;s 0 3")]
    [InlineData("nestedInASet", "n 3 0;inner 3 1;t 3 2;s 3 3")]
    [InlineData("nestedInASetOnAnEntryPoint", "n 3 0;inner 3 1;t 3 2;s 3 3")]
    [InlineData("nestedInASetInAStruct", "q 3 0;n 3 1;inner 3 2;t 3 3;s 3 4")]
    [InlineData("nestedInASetArray", "n 3 0;inner 3 1;t 3 2;s 3 3")]
    [InlineData("nestedInASetTwice", "i 3 0;t 3 1;s 3 2;j 3 3;t 3 4;s 3 5")]
    [InlineData("nestedInASetDeep", "n 3 0;mid 3 1;inner 3 2;t 3 3;s 3 4")]
    [InlineData("nestedInASetBlock", "pq 3 0;n 3 1;inner 3 2;t 3 3;s 3 4")]
    [InlineData("nestedInASetBesideTheSameSlot", "n 3 0;inner 3 1;t 3 2;s 3 3;real 0 1;t 0 2;s 0 3")]
    [InlineData("nestedInTwoSets", "a 3 0;inner 3 1;t 3 2;s 3 3;b 4 0;inner 4 1;t 4 2;s 4 3;real 0 1;t 0 2;s 0 3")]
    [InlineData("nestedInASetBesideAPushBlock", "n 3 0;inner 3 1;t 3 2;s 3 3;other 0 0;t 0 1;s 0 2")]
    [InlineData("mixedInASet", "m 2 4;a 2 5;inner 2 6;t 2 7;s 2 8;z 2 9;w 2 10")]
    public void Reflection_ResourcesInsideAConstantBuffer_AreReportedWhereTheyAreEmitted(string which, string expected)
    {
        string[] wanted = [.. expected.Split(';').Order(StringComparer.Ordinal)];

        using var compiler = SlangCompiler.Create();

        foreach (SlangOptimizationLevel optimization in new[] { SlangOptimizationLevel.None, SlangOptimizationLevel.Default })
        {
            using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
            using SlangProgram program = session.Compile(new SlangCompileRequest
            {
                ModuleName = "holder",
                Source = Source(which),
            });
            SlangReflection reflection = program.Reflection;
            var reported = new List<string>();

            for (int i = 0; i < reflection.DescriptorSetCount; i++)
            {
                foreach (SlangDescriptorBinding binding in reflection.Bindings(i))
                {
                    reported.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{binding.Name} {reflection.SetIndex(i)} {binding.Slot}"));
                }
            }

            _output.WriteLine($"{optimization}: {string.Join(";", reported)}");
            Assert.Equal(wanted, reported.Order(StringComparer.Ordinal));

            ReadOnlySpan<uint> words = program.Spirv(0);

            foreach ((uint set, uint slot, string name) in SpirvDecorations.ReadDescriptorBindings(words))
            {
                Assert.True(reflection.TryGetSet(set, out ReadOnlySpan<SlangDescriptorBinding> bindings));

                SlangDescriptorBinding match = Assert.Single(bindings.ToArray(), b => b.Slot == slot);

                Assert.Equal(name[(name.LastIndexOf('.') + 1)..], match.Name);
                Assert.Equal(
                    SpirvDecorations.ReadDescriptorType(words, set, slot),
                    SlangVulkanMapping.MapBindingType(match.Type));
            }
        }
    }

    /// <summary>A buffer inside a buffer has its own layout.</summary>
    [Fact]
    public void Reflection_ABufferInsideABuffer_HasALayout()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = session.Compile(new SlangCompileRequest { ModuleName = "holder", Source = Source("nestedInASet") });

        Assert.True(program.Reflection.TryGetBufferLayout(3, 1, out SlangBufferLayout? inner));
        Assert.Equal("inner", inner.Name);
        Assert.Equal(16u, inner.Size);
    }

    /// <summary>A storage image's declared format survives being inside a buffer.</summary>
    [Fact]
    public void Reflection_AnImageInsideABuffer_KeepsItsFormat()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = session.Compile(new SlangCompileRequest
        {
            ModuleName = "holder",
            Source = ShaderFixtures.Holder(
                "struct I { float4 v; [[vk::image_format(\"r32f\")]] RWTexture2D<float> img; };\nConstantBuffer<I> ci;",
                "",
                "ci.v + ci.img[int2(0)]"),
        });

        Assert.True(program.Reflection.TryGetSet(0, out ReadOnlySpan<SlangDescriptorBinding> bindings));
        Assert.Equal(
            Ahjo.Vulkan.Slang.Native.SlangImageFormat.SLANG_IMAGE_FORMAT_r32f,
            Assert.Single(bindings.ToArray(), static b => b.Name == "img").ImageFormat);
    }

    /// <summary>The mapped range is a multiple of 4; the reflected sizes are not changed.</summary>
    [Theory]
    [InlineData("struct P { uint8_t k; uint8_t j; uint8_t l; };\n[[vk::push_constant]] ConstantBuffer<P> pc;", "", "float(pc.k + pc.j + pc.l)", 3u, 4u)]
    [InlineData("", ", uniform uint16_t k", "float(k)", 2u, 4u)]
    [InlineData("", ", uniform float f", "f", 4u, 4u)]
    public void MapPushConstantRange_RoundsTheSizeUpToAMultipleOfFour(string declarations, string parameters, string expression, uint reflected, uint mapped)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = session.Compile(new SlangCompileRequest
        {
            ModuleName = "push",
            Source = ShaderFixtures.Holder(declarations, parameters, expression),
        });
        SlangReflection reflection = program.Reflection;
        SlangPushConstantRange range = Assert.Single(reflection.PushConstantRanges.ToArray());

        Assert.Equal(reflected, range.Size);
        Assert.True(reflection.TryGetPushConstantLayout(out SlangBufferLayout? layout));
        Assert.Equal(reflected, layout.Size);
        Assert.Equal(mapped, range.MapPushConstantRange().Size);
        Assert.Equal(mapped, Assert.Single(reflection.PushConstantRanges.MapPushConstantRanges()).Size);
    }

    /// <summary>
    /// A buffer that owns no descriptor range names nothing, and its element is
    /// not walked: Slang throws from that walk for this shape.
    /// </summary>
    [Fact]
    public void Reflection_ABufferWithNoDescriptor_NamesNothingElse()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = session.Compile(new SlangCompileRequest
        {
            ModuleName = "holder",
            Source = ShaderFixtures.SpecializationSizedPushBlock,
        });

        Assert.Equal("gOut", Assert.Single(program.Reflection.Bindings(0).ToArray()).Name);
    }

    private static string Source(string which)
    {
        const string Use = "cb.v + cb.t.Sample(cb.s, uv)";
        const string UseOnly = "cb.t.Sample(cb.s, uv)";
        const string UseNested = "n.z + n.inner.v + n.inner.t.Sample(n.inner.s, uv)";
        const string Globals = "Texture2D g0; Texture2D g1;";
        const string UseGlobals = " + g0.Load(int3(0)) + g1.Load(int3(0))";

        static string H(string declarations, string parameters, string expression)
            => ShaderFixtures.Holder(declarations, parameters, expression);

        return which switch
        {
            "global" => H("ConstantBuffer<Foo> cb;", "", Use),
            "entry" => H("", ", uniform ConstantBuffer<Foo> cb", Use),
            "globalResourcesOnly" => H("ConstantBuffer<Only> cb;", "", UseOnly),
            "entryResourcesOnly" => H("", ", uniform ConstantBuffer<Only> cb", UseOnly),
            "entryAfterGlobals" => H(Globals, ", uniform ConstantBuffer<Foo> cb", Use + UseGlobals),
            "entryResourcesOnlyAfterGlobals" => H(Globals, ", uniform ConstantBuffer<Only> cb", UseOnly + UseGlobals),
            "entryBlock" => H(Globals + " struct Q { float4 q; ConstantBuffer<Foo> inner; };", ", uniform ParameterBlock<Q> pq", "pq.q + pq.inner.v + pq.inner.t.Sample(pq.inner.s, uv)" + UseGlobals),
            "resourcesOnlyNested" => H("struct O2 { Only o; ConstantBuffer<Only> c; };\nConstantBuffer<O2> k;", "", "k.o.t.Sample(k.o.s, uv) + k.c.t.Sample(k.c.s, uv)"),
            "nested" => H("ConstantBuffer<N> n;", "", UseNested),
            "nestedInASet" => H(At3 + "ConstantBuffer<N> n;", "", UseNested),
            "nestedInASetOnAnEntryPoint" => H("", ", " + At3 + "uniform ConstantBuffer<N> n", UseNested),
            "nestedInASetInAStruct" => H("struct Bd { Texture2D q; ConstantBuffer<N> n; };\n" + At3 + "Bd bd;", "", "bd.n.z + bd.n.inner.v + bd.n.inner.t.Sample(bd.n.inner.s, uv) + bd.q.Load(int3(0))"),
            "nestedInASetArray" => H(At3 + "ConstantBuffer<N> n[2];", "", "n[1].z + n[0].inner.v + n[1].inner.t.Sample(n[0].inner.s, uv)"),
            "nestedInASetTwice" => H("struct Two { ConstantBuffer<Foo> i; ConstantBuffer<Foo> j; };\n" + At3 + "ConstantBuffer<Two> n;", "", "n.i.v + n.j.v + n.i.t.Sample(n.j.s, uv)"),
            "nestedInASetDeep" => H("struct M { ConstantBuffer<Foo> inner; float4 y; }; struct D { ConstantBuffer<M> mid; float4 z; };\n" + At3 + "ConstantBuffer<D> n;", "", "n.z + n.mid.y + n.mid.inner.v + n.mid.inner.t.Sample(n.mid.inner.s, uv)"),
            "nestedInASetBlock" => H("struct Q { float4 q; ConstantBuffer<N> n; };\n" + At3 + "ParameterBlock<Q> pq;", "", "pq.q + pq.n.z + pq.n.inner.v + pq.n.inner.t.Sample(pq.n.inner.s, uv)"),
            "nestedInASetBesideTheSameSlot" => H(At3 + "ConstantBuffer<N> n;\n[[vk::binding(1, 0)]] ConstantBuffer<Foo> real;", "", UseNested + " + real.v"),
            "nestedInTwoSets" => H(At3 + "ConstantBuffer<N> a;\n[[vk::binding(0, 4)]] ConstantBuffer<N> b;\n[[vk::binding(1, 0)]] ConstantBuffer<Foo> real;", "", "a.z + a.inner.v + b.inner.v + b.inner.t.Sample(a.inner.s, uv) + real.v"),
            "nestedInASetBesideAPushBlock" => H("struct Pu { float4 k; };\n" + At3 + "ConstantBuffer<N> n; [[vk::push_constant]] ConstantBuffer<Pu> pc; ConstantBuffer<Foo> other;", "", UseNested + " + pc.k + other.v"),
            "mixedInASet" => H("struct M { Texture2D a; float4 v; ConstantBuffer<Foo> inner; SamplerState z[3]; RWTexture2D<float4> w; };\n[[vk::binding(4, 2)]] ConstantBuffer<M> m;", "", "m.v + m.a.Load(int3(0)) + m.inner.v + m.inner.t.Load(int3(0)) + m.a.Sample(m.z[2], uv) + m.w[int2(0)] + m.inner.t.Sample(m.inner.s, uv)"),
            _ => throw new ArgumentOutOfRangeException(nameof(which), which, "No such program."),
        };
    }
}
