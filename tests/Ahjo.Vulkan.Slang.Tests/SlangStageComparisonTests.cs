using Ahjo.Vulkan.Slang.Internal;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Issue #255: which slots <c>SlangProgram.Spirv</c> compares between entry
/// points — a slot with exactly one declaration whose buffer holds an interface
/// value — and what it leaves alone.
/// </summary>
/// <remarks>
/// Nothing here needs a Vulkan device. The shapes were measured on
/// <c>v2026.22</c> (design spec E23 and E24).
/// </remarks>
public sealed class SlangStageComparisonTests
{
    private const string AB = "struct A { float4 v; };\nstruct B { float2 a; float2 b; float4 v; };\n";
    private const string Compute = "[shader(\"compute\")] [numthreads(1,1,1)] void ";
    private const string ThreadId = "uint3 id : SV_DispatchThreadID";

    /// <summary>
    /// Programs that are valid and whose two modules may differ at a slot. Every
    /// entry point is handed out.
    /// </summary>
    /// <param name="which">The program.</param>
    /// <param name="differ">
    /// Whether the two modules do lay some slot out differently. Asserted as a
    /// precondition, so that the row is about which slots are compared and not
    /// about modules that happen to match.
    /// </param>
    [Theory]
    [InlineData("heapStructured", true)]
    [InlineData("heapConstant", true)]
    [InlineData("heapMixedClass", false)]
    [InlineData("heapBothInEach", false)]
    [InlineData("heapBothInEachSwapped", false)]
    [InlineData("heapStages", true)]
    [InlineData("rawBytes", true)]
    [InlineData("aliasedBlocks", true)]
    [InlineData("aliasedBlocksBothInEach", false)]
    [InlineData("aliasedBlocksBothInEachSwapped", false)]
    [InlineData("entryParameters", true)]
    [InlineData("entryParametersWithInterfaces", true)]
    public void Spirv_ModulesThatLegitimatelyDifferAtASlot_AreHandedOut(string which, bool differ)
    {
        (string source, bool conforms) = Differing(which);

        using var compiler = SlangCompiler.Create();

        foreach (SlangOptimizationLevel optimization in new[] { SlangOptimizationLevel.None, SlangOptimizationLevel.Default })
        {
            using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
            using SlangProgram program = Compile(session, source, conforms);

            for (int i = 0; i < program.EntryPointCount; i++)
            {
                Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(i)[0]);
            }

            if (differ)
            {
                var every = new HashSet<(uint, uint)>();

                for (uint set = 0; set < 8; set++)
                {
                    for (uint binding = 0; binding < 8; binding++)
                    {
                        every.Add((set, binding));
                    }
                }

                Assert.NotNull(SlangBlockLayout.FirstDifference(
                    SlangBlockLayout.Read(program.Spirv(0), every),
                    SlangBlockLayout.Read(program.Spirv(1), every)));
            }
        }
    }

    /// <summary>
    /// One declaration holding an interface value, generated two ways: both entry
    /// points that declare it are refused, and the one that does not still emits.
    /// </summary>
    [Theory]
    [InlineData("parameterBlock")]
    [InlineData("constantBuffer")]
    [InlineData("looseGlobal")]
    [InlineData("structured")]
    [InlineData("structuredOfInterface")]
    [InlineData("readWriteOfInterface")]
    [InlineData("constantBufferArray")]
    [InlineData("structuredArray")]
    [InlineData("nestedBlock")]
    [InlineData("arrayMember")]
    [InlineData("generic")]
    [InlineData("explicitSpace")]
    [InlineData("blockWithTexture")]
    [InlineData("besideHandles")]
    [InlineData("twoPushBlocks")]
    public void Spirv_OneDeclarationGeneratedTwoWays_IsRefused(string which)
    {
        string source = Disagreeing(which);

        using var compiler = SlangCompiler.Create();

        foreach (SlangOptimizationLevel optimization in new[] { SlangOptimizationLevel.None, SlangOptimizationLevel.Default })
        {
            using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
            using SlangProgram program = Compile(session, source, conforms: true);

            var refused = Assert.Throws<SlangCompilationException>(() => program.Spirv(0).Length);

            Assert.Contains("different layouts for one block", refused.Message, StringComparison.Ordinal);
            Assert.Throws<SlangCompilationException>(() => program.Spirv(1).Length);
            Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(2)[0]);
        }
    }

    /// <summary>
    /// Known gaps: these two programs lay one block out two ways and are handed
    /// out, because the slot involved is not compared.
    /// </summary>
    [Theory]
    [InlineData("throughHandle")]
    [InlineData("sharedSlot")]
    public void Spirv_ADisagreementThatIsNotCompared_IsHandedOut(string which)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, Disagreeing(which), conforms: true);

        Assert.Equal(3, program.EntryPointCount);

        for (int i = 0; i < program.EntryPointCount; i++)
        {
            Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(i)[0]);
        }
    }

    /// <summary>
    /// A slot at which a module declares two variables is not read, so neither of
    /// them can stand for it.
    /// </summary>
    [Theory]
    [InlineData(new uint[] { 10 }, 1)]
    [InlineData(new uint[] { 10, 11 }, 0)]
    [InlineData(new uint[] { 11, 10 }, 0)]
    public void BlockLayout_ASlotWithTwoVariables_IsLeftOutWhateverTheOrder(uint[] order, int blocks)
    {
        const uint OpTypeFloat = 22;
        const uint OpTypeStruct = 30;
        const uint OpTypePointer = 32;
        const uint OpVariable = 59;
        const uint OpDecorate = 71;
        const uint OpMemberDecorate = 72;
        const uint DecorationBinding = 33;
        const uint DecorationDescriptorSet = 34;
        const uint DecorationOffset = 35;
        const uint Uniform = 2;

        var words = new List<uint> { ShaderFixtures.SpirvMagic, 0x00010500, 0, 100, 0 };

        void Add(uint opcode, params uint[] operands)
        {
            words.Add(((uint)(operands.Length + 1) << 16) | opcode);
            words.AddRange(operands);
        }

        Add(OpMemberDecorate, 2, 0, DecorationOffset, 0);
        Add(OpMemberDecorate, 3, 0, DecorationOffset, 16);

        foreach (uint id in order)
        {
            Add(OpDecorate, id, DecorationDescriptorSet, 0);
            Add(OpDecorate, id, DecorationBinding, 0);
        }

        Add(OpTypeFloat, 1, 32);
        Add(OpTypeStruct, 2, 1);
        Add(OpTypeStruct, 3, 1);
        Add(OpTypePointer, 4, Uniform, 2);
        Add(OpTypePointer, 5, Uniform, 3);

        foreach (uint id in order)
        {
            // Result type, result id, storage class.
            Add(OpVariable, id == 10 ? 4u : 5u, id, Uniform);
        }

        uint[] module = [.. words];

        Assert.Equal(blocks, SlangBlockLayout.Read(module, new HashSet<(uint, uint)> { (0, 0) }).Count);
        Assert.Empty(SlangBlockLayout.Read(module, new HashSet<(uint, uint)>()));
    }

    /// <summary>
    /// Two compute entry points, <c>first</c> and <c>second</c>, writing one
    /// expression each.
    /// </summary>
    private static string Two(string declarations, string first, string second)
        => AB + declarations + "\nRWStructuredBuffer<float4> gOut;\n"
            + Compute + "first(" + ThreadId + ") { gOut[id.x] = " + first + "; }\n"
            + Compute + "second(" + ThreadId + ") { gOut[id.x] = " + second + "; }\n";

    /// <summary>
    /// <see cref="Two"/> over two blocks that each hold one descriptor handle,
    /// <c>gA.h</c> and <c>gB.h</c>.
    /// </summary>
    private static string Handles(string a, string b, string first, string second, bool bDeclaredFirst = false)
    {
        const string BlockA = "ParameterBlock<HA> gA;\n";
        const string BlockB = "ParameterBlock<HB> gB;\n";

        return Two(
            $"struct HA {{ {a} h; }};\nstruct HB {{ {b} h; }};\n"
                + (bDeclaredFirst ? BlockB + BlockA : BlockA + BlockB),
            first,
            second);
    }

    private static (string Source, bool Conforms) Differing(string which)
    {
        const string StructuredA = "StructuredBuffer<A>.Handle";
        const string StructuredB = "StructuredBuffer<B>.Handle";
        const string AliasA = "[[vk::binding(0, 1)]] ConstantBuffer<A> gA;\n";
        const string AliasB = "[[vk::binding(0, 1)]] ConstantBuffer<B> gB;\n";

        return which switch
        {
            "heapStructured" => (Handles(StructuredA, StructuredB, "gA.h[id.x].v", "gB.h[id.x].v"), false),
            "heapConstant" => (Handles("ConstantBuffer<A>.Handle", "ConstantBuffer<B>.Handle", "gA.h.v", "gB.h.v"), false),
            "heapMixedClass" => (Handles("ConstantBuffer<A>.Handle", StructuredB, "gA.h.v", "gB.h[id.x].v"), false),
            "heapBothInEach" => (
                Handles(StructuredA, StructuredB, "gA.h[id.x].v + gB.h[id.x].v", "gB.h[id.x].v + gA.h[id.x].v"),
                false),
            "heapBothInEachSwapped" => (
                Handles(
                    StructuredA,
                    StructuredB,
                    "gB.h[id.x].v + gA.h[id.x].v",
                    "gA.h[id.x].v + gB.h[id.x].v",
                    bDeclaredFirst: true),
                false),
            "heapStages" => (
                "struct Handles { StructuredBuffer<float4x4>.Handle transforms; StructuredBuffer<float4>.Handle colors; };\n"
                    + "ParameterBlock<Handles> gH;\n"
                    + "[shader(\"vertex\")] float4 vertexMain(float3 p : POSITION) : SV_Position { return mul(gH.transforms[0], float4(p, 1.0)); }\n"
                    + "[shader(\"fragment\")] float4 fragmentMain() : SV_Target { return gH.colors[0]; }\n",
                false),
            "rawBytes" => (
                Two("ByteAddressBuffer gBytes;", "gBytes.Load<float4>(0)", "float4(gBytes.Load<uint>(0))"),
                false),
            "aliasedBlocks" => (Two(AliasA + AliasB, "gA.v", "gB.v"), false),
            "aliasedBlocksBothInEach" => (Two(AliasA + AliasB, "gA.v + gB.v", "gB.v + gA.v"), false),
            "aliasedBlocksBothInEachSwapped" => (Two(AliasB + AliasA, "gB.v + gA.v", "gA.v + gB.v"), false),
            "entryParameters" => (
                AB + "RWStructuredBuffer<float4> gOut;\n"
                    + Compute + "first(" + ThreadId + ", [[vk::binding(0, 1)]] uniform ConstantBuffer<A> cb) { gOut[id.x] = cb.v; }\n"
                    + Compute + "second(" + ThreadId + ", [[vk::binding(0, 1)]] uniform ConstantBuffer<B> cb) { gOut[id.x] = cb.v; }\n",
                false),
            "entryParametersWithInterfaces" => (
                ShaderFixtures.SizedByUseInterface
                    + "struct P1 { ISurface s; float4 after; }; struct P2 { float4 lead; ISurface s; float4 after; };\n"
                    + "RWStructuredBuffer<float4> gOut;\n"
                    + Compute + "first(" + ThreadId + ", [[vk::binding(0, 1)]] uniform ConstantBuffer<P1> cb) { gOut[id.x] = cb.s.shade() * cb.after; }\n"
                    + Compute + "second(" + ThreadId + ", [[vk::binding(0, 1)]] uniform ConstantBuffer<P2> cb) { gOut[id.x] = cb.s.shade() * cb.after * cb.lead; }\n",
                true),
            _ => throw new ArgumentOutOfRangeException(nameof(which), which, "No such program."),
        };
    }

    /// <summary>
    /// <c>plainFs</c> and <c>constructsFs</c> over one declaration, and
    /// <c>untouchedVs</c>, which declares nothing of it.
    /// </summary>
    private static string Disagreement(string types, string declaration, string surface, string after)
        => ShaderFixtures.SizedByUseInterface + types + "\n" + declaration + "\n"
            + "[shader(\"fragment\")] float4 plainFs(float4 p : SV_Position) : SV_Target { return " + surface + ".shade() * " + after + "; }\n"
            + "[shader(\"fragment\")] float4 constructsFs(float4 p : SV_Position) : SV_Target\n"
            + "{ ISurface s = " + surface + "; if (p.x > 0.5) { Huge h; h.m = float4x4(p, p, p, p); h.n = h.m; s = h; } return s.shade() * " + after + "; }\n"
            + "[shader(\"vertex\")] float4 untouchedVs(float3 q : POSITION) : SV_Position { return float4(q, 1.0); }\n";

    private static string Disagreeing(string which)
    {
        const string P = ShaderFixtures.SizedByUseParams;

        return which switch
        {
            "parameterBlock" => Disagreement(P, "ParameterBlock<Params> gP;", "gP.surface", "gP.after"),
            "constantBuffer" => Disagreement(P, "ConstantBuffer<Params> gP;", "gP.surface", "gP.after"),
            "looseGlobal" => Disagreement(P, "uniform Params gP;", "gP.surface", "gP.after"),
            "structured" => Disagreement(
                P, "StructuredBuffer<Params> gP;", "gP[uint(p.x)].surface", "gP[uint(p.x)].after"),
            "structuredOfInterface" => Disagreement(
                "", "StructuredBuffer<ISurface> gS;", "gS[uint(p.x)]", "float4(1)"),
            "readWriteOfInterface" => Disagreement(
                "", "RWStructuredBuffer<ISurface> gS;", "gS[uint(p.x)]", "float4(1)"),
            "constantBufferArray" => Disagreement(
                P, "ConstantBuffer<Params> gP[2];", "gP[1].surface", "gP[1].after"),
            "structuredArray" => Disagreement(
                P, "StructuredBuffer<Params> gP[2];", "gP[1][0].surface", "gP[1][0].after"),
            "nestedBlock" => Disagreement(
                P + "struct Outer { float4 w; ParameterBlock<Params> inner; };",
                "ParameterBlock<Outer> gO;",
                "gO.inner.surface",
                "gO.inner.after * gO.w"),
            "arrayMember" => Disagreement(
                "struct Many { ISurface surfaces[2]; float4 after; };",
                "ParameterBlock<Many> gP;",
                "gP.surfaces[1]",
                "gP.after"),
            "generic" => Disagreement(
                "struct Wrap<T> { T value; float4 after; };",
                "ConstantBuffer<Wrap<ISurface>> gP;",
                "gP.value",
                "gP.after"),
            "explicitSpace" => Disagreement(
                P, "[[vk::binding(0, 3)]] ConstantBuffer<Params> gP;", "gP.surface", "gP.after"),
            "blockWithTexture" => Disagreement(
                "struct Tex { Texture2D t; ISurface surface; float4 after; };",
                "ParameterBlock<Tex> gP;",
                "gP.surface",
                "gP.after * gP.t.Load(int3(0))"),
            "besideHandles" => Disagreement(
                P + "struct H { StructuredBuffer<float4>.Handle a; StructuredBuffer<float2>.Handle b; };",
                "ParameterBlock<Params> gP; ParameterBlock<H> gH;",
                "gP.surface",
                "gP.after * gH.a[0] * gH.b[0].x"),

            // The vertex entry point reads the second push block, so that both
            // blocks are used.
            "twoPushBlocks" => Disagreement(
                    P + "struct Push { float4 v; };",
                    "ParameterBlock<Params> gP; [[vk::push_constant]] ConstantBuffer<Push> a; [[vk::push_constant]] ConstantBuffer<Push> b;",
                    "gP.surface",
                    "gP.after * a.v")
                .Replace("return float4(q, 1.0);", "return float4(q, 1.0) + b.v;", StringComparison.Ordinal),
            "throughHandle" => Disagreement(
                P + "struct H { ConstantBuffer<Params>.Handle h; };",
                "ParameterBlock<H> gH;",
                "gH.h.surface",
                "gH.h.after"),
            "sharedSlot" => Disagreement(
                P,
                "[[vk::binding(0, 1)]] ConstantBuffer<Params> gP; [[vk::binding(0, 1)]] ConstantBuffer<Params> gQ;",
                "gP.surface",
                "gP.after"),
            _ => throw new ArgumentOutOfRangeException(nameof(which), which, "No such program."),
        };
    }

    private static SlangProgram Compile(SlangSession session, string source, bool conforms)
        => session.Compile(new SlangCompileRequest
        {
            ModuleName = "stageComparison",
            Source = source,
            TypeConformances = conforms ? [new SlangTypeConformance("Small", "ISurface")] : [],
        });
}
