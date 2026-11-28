using Ahjo.Vulkan.Slang.Internal;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Issue #255: the one code generation pass behind <c>SlangProgram.Spirv</c>, and
/// the two checks that came with it — the mismatched <c>OpCopyLogical</c> and
/// entry points that disagree about a block's layout.
/// </summary>
/// <remarks>
/// Nothing here needs a Vulkan device. The shapes were measured on
/// <c>v2026.22</c>.
/// </remarks>
public sealed class SlangGenerationTests
{
    private readonly ITestOutputHelper _output;

    public SlangGenerationTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// A failure is remembered: the second call throws what the first one did.
    /// </summary>
    [Fact]
    public void Spirv_AFailure_IsCachedAndRethrownIdentically()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session,
            "cachedFailure",
            ShaderFixtures.InterfaceResourceSurfaceModule,
            new SlangTypeConformance("Glossy", "ISurface"));

        Assert.Equal(1, program.Reflection.DescriptorSetCount);

        var first = Assert.Throws<SlangCompilationException>(() => program.Spirv(0).Length);
        var second = Assert.Throws<SlangCompilationException>(() => program.Spirv(0).Length);

        Assert.Equal(first.Message, second.Message);
        Assert.Equal(first.Diagnostics, second.Diagnostics);
    }

    /// <summary>
    /// Reading an interface-typed field through read/write memory generates an
    /// invalid copy, which is refused at both optimization levels.
    /// </summary>
    /// <remarks>
    /// <b>If this fails because Slang now emits a valid module, retire the
    /// check</b> — the steps are in
    /// <c>docs/upstream/slang-rwstructuredbuffer-interface-copy.md</c>.
    /// </remarks>
    [Theory]
    [InlineData(ShaderFixtures.ReadWriteInterfaceFieldRead, Slang.SlangOptimizationLevel.None)]
    [InlineData(ShaderFixtures.ReadWriteInterfaceFieldRead, Slang.SlangOptimizationLevel.Default)]
    [InlineData(ShaderFixtures.RasterizerOrderedInterfaceFieldRead, Slang.SlangOptimizationLevel.None)]
    [InlineData(ShaderFixtures.RasterizerOrderedInterfaceFieldRead, Slang.SlangOptimizationLevel.Default)]
    public void Spirv_ReadOfAnInterfaceFieldFromReadWriteMemory_IsRefused(
        string source,
        Slang.SlangOptimizationLevel optimization)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
        using SlangProgram program = Compile(
            session, "readWriteRead", source, new SlangTypeConformance("Plain", "IShade"));

        var refused = Assert.Throws<SlangCompilationException>(() => program.Spirv(0).Length);

        _output.WriteLine(refused.Message);

        Assert.Contains("OpCopyLogical", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// The neighbouring shapes emit: a read-only buffer, a read/write buffer
    /// whose interface field is untouched, and a read/write buffer of the
    /// interface itself.
    /// </summary>
    [Theory]
    [InlineData(ShaderFixtures.ReadOnlyInterfaceFieldRead, Slang.SlangOptimizationLevel.None)]
    [InlineData(ShaderFixtures.ReadOnlyInterfaceFieldRead, Slang.SlangOptimizationLevel.Default)]
    [InlineData(ShaderFixtures.ReadWriteOtherMemberRead, Slang.SlangOptimizationLevel.None)]
    [InlineData(ShaderFixtures.ReadWriteOtherMemberRead, Slang.SlangOptimizationLevel.Default)]
    [InlineData(ShaderFixtures.ReadWriteInterfaceElementRead, Slang.SlangOptimizationLevel.None)]
    [InlineData(ShaderFixtures.ReadWriteInterfaceElementRead, Slang.SlangOptimizationLevel.Default)]
    public void Spirv_ReadOnlyOrUntouchedInterfaceMemory_Emits(
        string source,
        Slang.SlangOptimizationLevel optimization)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
        using SlangProgram program = Compile(
            session, "readOnlyRead", source, new SlangTypeConformance("Plain", "IShade"));

        Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(0)[0]);
    }

    /// <summary>
    /// An interface value in a struct nested inside a constant buffer or
    /// parameter block gives an invalid copy, with or without
    /// <c>[anyValueSize]</c>, and the refusal names that cause.
    /// </summary>
    [Theory]
    [InlineData("ConstantBuffer<Outer> gO;", "")]
    [InlineData("ConstantBuffer<Outer> gO;", "[anyValueSize(128)] ")]
    [InlineData("ParameterBlock<Outer> gO;", "")]
    [InlineData("ParameterBlock<Outer> gO;", "[anyValueSize(128)] ")]
    public void Spirv_AnInterfaceInANestedStructOfABlock_IsRefused(string declaration, string attribute)
    {
        using var compiler = SlangCompiler.Create();

        foreach (Slang.SlangOptimizationLevel optimization in new[] { Slang.SlangOptimizationLevel.None, Slang.SlangOptimizationLevel.Default })
        {
            using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
            using SlangProgram program = Compile(
                session,
                "nestedInterface",
                attribute + ShaderFixtures.ReassignedInterfaceRead(
                    "struct Outer { Params p; float4 tail; };", declaration, "gO.p.surface"),
                new SlangTypeConformance("Small", "ISurface"));

            var refused = Assert.Throws<SlangCompilationException>(() => program.Spirv(0).Length);

            _output.WriteLine(refused.Message);

            Assert.Contains("OpCopyLogical", refused.Message, StringComparison.Ordinal);
            Assert.Contains(
                "nested inside a constant buffer or parameter block", refused.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The two placements that message names as alternatives emit: the field
    /// directly in the block's element type, and a read from a
    /// <c>StructuredBuffer</c>.
    /// </summary>
    [Theory]
    [InlineData("", "ConstantBuffer<Params> gO;", "gO.surface")]
    [InlineData("struct Outer { float4 head; Params p; };", "StructuredBuffer<Outer> gO;", "gO[0].p.surface")]
    public void Spirv_TheAlternativesTheMessageNames_Emit(string types, string declaration, string surface)
    {
        using var compiler = SlangCompiler.Create();

        foreach (Slang.SlangOptimizationLevel optimization in new[] { Slang.SlangOptimizationLevel.None, Slang.SlangOptimizationLevel.Default })
        {
            using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
            using SlangProgram program = Compile(
                session,
                "nestedInterfaceAlternative",
                ShaderFixtures.ReassignedInterfaceRead(types, declaration, surface),
                new SlangTypeConformance("Small", "ISurface"));

            Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(0)[0]);
        }
    }

    // Ids of the hand-built types: 1 float, 7 uint, 20 int, 2 the constant 2,
    // 3 and 4 struct { float }, 5 struct { float, float }, 6 float[2],
    // 8 struct { uint }, 21 struct { int }.
    [Theory]
    [InlineData("scalarResult", true)]
    [InlineData("memberCount", true)]
    [InlineData("memberType", true)]
    [InlineData("memberSignedness", true)]
    [InlineData("matchingDistinctStructs", false)]
    [InlineData("identicalTypes", true)]
    [InlineData("unrecordedOperand", false)]
    [InlineData("truncated", false)]
    public void MismatchedCopy_UnitCases(string which, bool reported)
    {
        const uint OpLoad = 61;
        const uint OpCopyLogical = 400;

        // Operands of each: result type, result id, operand.
        uint[] words = which switch
        {
            "scalarResult" => Module([OpLoad, 3, 10, 90], [OpCopyLogical, 1, 11, 10]),
            "memberCount" => Module([OpLoad, 5, 10, 90], [OpCopyLogical, 3, 11, 10]),
            "memberType" => Module([OpLoad, 8, 10, 90], [OpCopyLogical, 3, 11, 10]),
            "memberSignedness" => Module([OpLoad, 21, 10, 90], [OpCopyLogical, 8, 11, 10]),
            "matchingDistinctStructs" =>Module([OpLoad, 4, 10, 90], [OpCopyLogical, 3, 11, 10]),
            "identicalTypes" => Module([OpLoad, 3, 10, 90], [OpCopyLogical, 3, 11, 10]),
            "unrecordedOperand" => Module([OpCopyLogical, 3, 11, 10]),

            // A mismatched copy whose instruction claims more words than remain.
            _ => [.. Module([OpLoad, 5, 10, 90]), (4u << 16) | OpCopyLogical, 3u],
        };

        Assert.Equal(reported, SlangMismatchedCopy.TryFind(words, out uint resultId));
        Assert.Equal(reported ? 11u : 0u, resultId);
    }

    /// <summary>
    /// Entry points generated with different layouts for one block are all
    /// refused; the one that does not declare it still emits; and sizing the
    /// interface removes the disagreement.
    /// </summary>
    [Theory]
    [InlineData(Slang.SlangOptimizationLevel.None)]
    [InlineData(Slang.SlangOptimizationLevel.Default)]
    public void Spirv_StagesWithDifferentLayouts_AreRefused(Slang.SlangOptimizationLevel optimization)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
        using SlangProgram program = Compile(
            session,
            "disagreeingStages",
            ShaderFixtures.DisagreeingStages,
            new SlangTypeConformance("Small", "ISurface"));

        program.GenerateAll();

        Assert.Equal(32u, OffsetOfSecondMember(program, IndexOf(program, "plainFs")));
        Assert.Equal(144u, OffsetOfSecondMember(program, IndexOf(program, "constructsFs")));

        foreach (string name in new[] { "plainFs", "constructsFs", "onlyAfterFs" })
        {
            int index = IndexOf(program, name);
            var refused = Assert.Throws<SlangCompilationException>(() => program.Spirv(index).Length);

            _output.WriteLine(refused.Message);

            Assert.Contains("different layouts for one block", refused.Message, StringComparison.Ordinal);
            Assert.Contains("member 'after'", refused.Message, StringComparison.Ordinal);
            Assert.Empty(refused.Diagnostics);
        }

        Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(IndexOf(program, "untouchedVs"))[0]);

        using SlangProgram sized = Compile(
            session,
            "agreeingStages",
            "[anyValueSize(128)]\n" + ShaderFixtures.DisagreeingStages,
            new SlangTypeConformance("Small", "ISurface"));

        for (int i = 0; i < sized.EntryPointCount; i++)
        {
            Assert.Equal(ShaderFixtures.SpirvMagic, sized.Spirv(i)[0]);
        }
    }

    /// <summary>
    /// The first call generates every entry point, and one that fails leaves the
    /// others usable.
    /// </summary>
    [Fact]
    public void Spirv_AnEntryPointThatCannotGenerate_LeavesTheOthersUsable()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session,
            "oneCannotGenerate",
            ShaderFixtures.OneEntryPointCannotGenerate,
            new SlangTypeConformance("Glossy", "ISurface"));

        ReadOnlySpan<uint> vertex = program.Spirv(0);

        Assert.Equal(ShaderFixtures.SpirvMagic, vertex[0]);
        Assert.Throws<SlangCompilationException>(() => program.Spirv(1).Length);
        Assert.True(vertex.SequenceEqual(program.Spirv(0)));
    }

    private static SlangProgram Compile(
        SlangSession session,
        string moduleName,
        string source,
        params SlangTypeConformance[] conformances)
        => session.Compile(new SlangCompileRequest
        {
            ModuleName = moduleName,
            Source = source,
            TypeConformances = conformances,
        });

    private static int IndexOf(SlangProgram program, string name)
    {
        for (int i = 0; i < program.EntryPointCount; i++)
        {
            if (program.EntryPoint(i).Name == name)
            {
                return i;
            }
        }

        throw new InvalidOperationException($"No entry point '{name}'.");
    }

    private static uint OffsetOfSecondMember(SlangProgram program, int entryPoint)
    {
        Assert.True(program.TryGetModule(entryPoint, out ReadOnlySpan<uint> words));

        return Assert.Single(
            SpirvDecorations.ReadMemberOffsets(words),
            static m => m.StructName == "Params_std140" && m.Index == 1).Offset;
    }

    /// <summary>
    /// A header, the types above, and the given instructions, each written as its
    /// opcode followed by its operands.
    /// </summary>
    private static uint[] Module(params uint[][] instructions)
    {
        var words = new List<uint> { ShaderFixtures.SpirvMagic, 0x00010500, 0, 100, 0 };

        void Add(params uint[] instruction)
        {
            words.Add(((uint)instruction.Length << 16) | instruction[0]);
            words.AddRange(instruction[1..]);
        }

        Add(22, 1, 32); // OpTypeFloat
        Add(21, 7, 32, 0); // OpTypeInt
        Add(43, 7, 2, 2); // OpConstant: type, id, value
        Add(30, 3, 1); // OpTypeStruct
        Add(30, 4, 1);
        Add(30, 5, 1, 1);
        Add(28, 6, 1, 2); // OpTypeArray: id, element, length
        Add(30, 8, 7);
        Add(21, 20, 32, 1); // OpTypeInt, signed
        Add(30, 21, 20);

        foreach (uint[] instruction in instructions)
        {
            Add(instruction);
        }

        return [.. words];
    }
}
