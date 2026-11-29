using Ahjo.Vulkan.Slang.Internal;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Issue #255: code generation behind <c>SlangProgram.Spirv</c>, and the check
/// for a mismatched <c>OpCopyLogical</c> applied to each module.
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
    /// A second call throws what the first one did.
    /// </summary>
    [Fact]
    public void Spirv_AFailure_IsThrownIdenticallyEveryTime()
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
    [InlineData("arraysOfOneSpecializedLength", true)]
    [InlineData("arraysOfOneConstantLength", false)]
    [InlineData("arraysOfOneSpecializedLengthOtherElement", true)]
    [InlineData("arraysOfTwoSpecializedLengths", true)]
    [InlineData("arraysOfASpecializedAndAConstantLength", true)]
    [InlineData("arraysOfEqualConstantLengths", false)]
    [InlineData("arraysOfDifferentConstantLengths", true)]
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
            // spirv-val accepts this module and the check refuses it, on
            // purpose (spec D17, E30).
            "arraysOfOneSpecializedLength" => Module([OpLoad, 41, 10, 90], [OpCopyLogical, 40, 11, 10]),
            "arraysOfOneConstantLength" => Module([OpLoad, 47, 10, 90], [OpCopyLogical, 44, 11, 10]),
            "arraysOfOneSpecializedLengthOtherElement" => Module([OpLoad, 42, 10, 90], [OpCopyLogical, 40, 11, 10]),
            "arraysOfTwoSpecializedLengths" => Module([OpLoad, 43, 10, 90], [OpCopyLogical, 40, 11, 10]),
            "arraysOfASpecializedAndAConstantLength" => Module([OpLoad, 44, 10, 90], [OpCopyLogical, 40, 11, 10]),
            // spirv-val rejects this module and the check is more lenient.
            "arraysOfEqualConstantLengths" => Module([OpLoad, 45, 10, 90], [OpCopyLogical, 44, 11, 10]),
            "arraysOfDifferentConstantLengths" => Module([OpLoad, 46, 10, 90], [OpCopyLogical, 44, 11, 10]),

            // A mismatched copy whose instruction claims more words than remain.
            _ => [.. Module([OpLoad, 5, 10, 90]), (4u << 16) | OpCopyLogical, 3u],
        };

        Assert.Equal(reported, SlangMismatchedCopy.TryFind(words, out uint resultId));
        Assert.Equal(reported ? 11u : 0u, resultId);
    }

    /// <summary>
    /// A known gap, pinned: entry points that lay one interface block out
    /// differently are both handed out (#286). Reflection refuses to size the
    /// block.
    /// </summary>
    [Theory]
    [InlineData(Slang.SlangOptimizationLevel.None)]
    [InlineData(Slang.SlangOptimizationLevel.Default)]
    public void Spirv_StagesWithDifferentLayouts_AreHandedOut(Slang.SlangOptimizationLevel optimization)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
        using SlangProgram program = Compile(
            session,
            "disagreeingStages",
            ShaderFixtures.DisagreeingStages,
            new SlangTypeConformance("Small", "ISurface"));

        Assert.Equal(32u, OffsetOfSecondMember(program, IndexOf(program, "plainFs")));
        Assert.Equal(144u, OffsetOfSecondMember(program, IndexOf(program, "constructsFs")));
        Assert.Throws<NotSupportedException>(() => program.Reflection.TryGetBufferLayout(1, 0, out _));
    }

    /// <summary>
    /// A copy of a buffer array sized by a specialization constant is refused,
    /// and the message names that cause. Reflection is not read: Slang throws
    /// from it, or ends the process, for this shape.
    /// </summary>
    [Theory]
    [InlineData(Slang.SlangOptimizationLevel.None)]
    [InlineData(Slang.SlangOptimizationLevel.Default)]
    public void Spirv_ACopyOfASpecializationSizedBufferArray_IsRefused(Slang.SlangOptimizationLevel optimization)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(new SlangSessionDescription { Optimization = optimization });
        using SlangProgram program = Compile(session, "specializationArray", ShaderFixtures.SpecializationSizedArrayCopy);

        var refused = Assert.Throws<SlangCompilationException>(() => program.Spirv(0).Length);

        _output.WriteLine(refused.Message);

        Assert.Contains("OpCopyLogical", refused.Message, StringComparison.Ordinal);
        Assert.Contains("specialization constant", refused.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// An entry point that cannot generate leaves the others usable.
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
        return Assert.Single(
            SpirvDecorations.ReadMemberOffsets(program.Spirv(entryPoint)),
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

        // 30 and 31: specialization constants of one default. 32 and 33: the
        // constants 2 and 3. Arrays 40 to 46 hold struct 3, 4 or 8.
        Add(50, 7, 30, 4); // OpSpecConstant: type, id, default
        Add(50, 7, 31, 4);
        Add(43, 7, 32, 2);
        Add(43, 7, 33, 3);
        Add(28, 40, 3, 30);
        Add(28, 41, 4, 30);
        Add(28, 42, 8, 30);
        Add(28, 43, 4, 31);
        Add(28, 44, 3, 32);
        Add(28, 45, 4, 2);
        Add(28, 46, 4, 33);
        Add(28, 47, 4, 32);

        foreach (uint[] instruction in instructions)
        {
            Add(instruction);
        }

        return [.. words];
    }
}
