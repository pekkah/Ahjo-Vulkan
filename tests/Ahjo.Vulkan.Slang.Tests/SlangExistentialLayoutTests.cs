using Ahjo.Vulkan.Slang.Native;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Issue #255: buffers that hold a value of an interface type. Which layouts
/// reflection reports, checked against the decorations in the emitted SPIR-V,
/// and which it refuses.
/// </summary>
/// <remarks>
/// Nothing here needs a Vulkan device. The refusal conditions were measured on
/// <c>v2026.22</c>, not derived (design spec E11 / E12).
/// </remarks>
public sealed class SlangExistentialLayoutTests
{
    private readonly ITestOutputHelper _output;

    public SlangExistentialLayoutTests(ITestOutputHelper output) => _output = output;

    /// <summary>
    /// A layout that passes the conditions is the emitted one: its size, every
    /// top-level member offset and, for a structured buffer, the element stride.
    /// </summary>
    [Theory]
    [InlineData(48, true, "Block", 64u)]
    [InlineData(16, false, "TrailingInt", 64u)]
    [InlineData(32, false, "Array", 112u)]
    [InlineData(48, true, "Structured", 64u)]
    [InlineData(16, false, "StructuredFloat2", 40u)]
    [InlineData(48, false, "Generic", 80u)]
    public void Reflection_ReportableInterfaceLayout_MatchesTheEmittedSpirv(
        int anyValueSize,
        bool wide,
        string shape,
        uint size)
    {
        bool generic = shape == "Generic";

        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session,
            generic ? ShaderFixtures.ExistentialGenericWrapper : ShaderFixtures.ExistentialSurface(anyValueSize, wide, shape),
            new SlangTypeConformance("Impl", "ISurface"));
        SlangReflection reflection = program.Reflection;
        (uint set, uint slot) = OnlyBinding(reflection);

        Assert.True(reflection.TryGetBufferLayout(set, slot, out SlangBufferLayout? layout));
        Assert.Equal(size, layout.Size);

        ReadOnlySpan<uint> words = program.Spirv(0);

        string element = generic
            ? "Wrap_std140"
            : shape switch
            {
                "Block" => "Tuple_std140",
                "Structured" => "Tuple_std430",
                "StructuredFloat2" => "Params_std430",
                _ => "Params_std140",
            };

        List<(string StructName, string MemberName, uint Index, uint Offset)> offsets =
            SpirvDecorations.ReadMemberOffsets(words);
        int compared = 0;

        foreach (SlangBufferMember member in layout.Members)
        {
            if (member.ParentIndex >= 0)
            {
                continue;
            }

            Assert.Equal(
                Assert.Single(offsets, o => o.StructName == element && o.MemberName == member.Name).Offset,
                member.Offset);
            compared++;
        }

        // An element that is the interface itself has no members to compare;
        // its extent or stride is the check.
        bool elementIsTheInterface = shape is "Block" or "Structured";

        Assert.Equal(elementIsTheInterface, compared == 0);

        if (shape == "Block")
        {
            Assert.Equal(size, BlockExtent(words));
        }

        if (shape.StartsWith("Structured", StringComparison.Ordinal))
        {
            Assert.Equal(
                size,
                Assert.Single(SpirvDecorations.ReadArrayStrides(words), a => a.ElementStructName == element).Stride);
        }
    }

    /// <summary>
    /// A layout reflection reports wrongly is refused, naming the condition that
    /// failed. The second half is the precondition: the unchecked report really
    /// does disagree with the module.
    /// </summary>
    /// <remarks>
    /// <b>A precondition failure after a Slang bump means shader-slang/slang#12092
    /// or #14181 moved: re-measure design spec E11</b> before changing the rule.
    /// </remarks>
    [Theory]
    [InlineData("none-wide-Block", "interface 'ISurface' at 'gSurface' declares no [anyValueSize(N)]")]
    [InlineData("8-narrow-TrailingInt", "[anyValueSize] on interface 'ISurface' gives a payload of 8 bytes, not a multiple of 16 that is at least 16")]
    [InlineData("48-wide-LeadFloat", "member 'gParams.surface' is at offset 4, not a multiple of 16")]
    [InlineData("16-narrow-StructuredInt", "the element size 36 is not a multiple of 8")]
    [InlineData("inherited", "interface 'ISurface' at 'gSurface' declares no [anyValueSize(N)]")]
    [InlineData("two-interfaces", "interface 'IOther' at 'gParams.second' declares no [anyValueSize(N)]")]
    public void Reflection_WrongInterfaceLayout_IsRefused(string which, string clause)
    {
        string source = which switch
        {
            "none-wide-Block" => ShaderFixtures.ExistentialSurface(null, true, "Block"),
            "8-narrow-TrailingInt" => ShaderFixtures.ExistentialSurface(8, false, "TrailingInt"),
            "48-wide-LeadFloat" => ShaderFixtures.ExistentialSurface(48, true, "LeadFloat"),
            "16-narrow-StructuredInt" => ShaderFixtures.ExistentialSurface(16, false, "StructuredInt"),
            "inherited" => ShaderFixtures.ExistentialInheritedSize,
            _ => ShaderFixtures.ExistentialTwoInterfaces,
        };

        SlangTypeConformance[] conformances = which == "two-interfaces"
            ? [new SlangTypeConformance("Impl", "ISurface"), new SlangTypeConformance("Oth", "IOther")]
            : [new SlangTypeConformance("Impl", "ISurface")];

        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(session, source, conformances);
        SlangReflection reflection = program.Reflection;
        (uint set, uint slot) = OnlyBinding(reflection);

        var refused = Assert.Throws<NotSupportedException>(() => reflection.TryGetBufferLayout(set, slot, out _));

        _output.WriteLine(refused.Message);

        Assert.Contains("holds a value of an interface type", refused.Message, StringComparison.Ordinal);
        Assert.Contains(clause, refused.Message, StringComparison.Ordinal);

        Assert.True(reflection.TryGetBufferLayoutUnchecked(set, slot, out SlangBufferLayout? unchecked_));

        ReadOnlySpan<uint> words = program.Spirv(0);
        List<(string StructName, string MemberName, uint Index, uint Offset)> offsets =
            SpirvDecorations.ReadMemberOffsets(words);

        uint Emitted(string structName, string member)
            => Assert.Single(offsets, o => o.StructName == structName && o.MemberName == member).Offset;

        uint Reflected(string member)
        {
            Assert.True(unchecked_.TryGetMember(member, out SlangBufferMember found));

            return found.Offset;
        }

        switch (which)
        {
            case "none-wide-Block":
            case "inherited":
                Assert.Equal(32u, unchecked_.Size);
                Assert.Equal(64u, BlockExtent(words));

                break;

            case "8-narrow-TrailingInt":
                Assert.Equal(40u, Reflected("after"));
                Assert.Equal(48u, Emitted("Params_std140", "after"));

                break;

            case "48-wide-LeadFloat":
                Assert.Equal(4u, Reflected("surface"));
                Assert.Equal(16u, Emitted("Params_std140", "surface"));

                break;

            case "16-narrow-StructuredInt":
                Assert.Equal(36u, unchecked_.Size);
                Assert.Equal(
                    40u,
                    Assert.Single(SpirvDecorations.ReadArrayStrides(words), a => a.ElementStructName == "Params_std430").Stride);

                break;

            default:
                Assert.Equal(96u, Reflected("after"));
                Assert.Equal(128u, Emitted("Params_std140", "after"));

                break;
        }
    }

    /// <summary>
    /// Shapes the conditions refuse although the report matched the module when
    /// measured: the rule cannot prove them.
    /// </summary>
    [Theory]
    [InlineData(null, "Block")]
    [InlineData(8, "Block")]
    [InlineData(16, "StructuredLead")]
    public void Reflection_UnprovableInterfaceLayout_IsRefusedConservatively(int? anyValueSize, string shape)
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session,
            ShaderFixtures.ExistentialSurface(anyValueSize, false, shape),
            new SlangTypeConformance("Impl", "ISurface"));
        SlangReflection reflection = program.Reflection;
        (uint set, uint slot) = OnlyBinding(reflection);

        var refused = Assert.Throws<NotSupportedException>(() => reflection.TryGetBufferLayout(set, slot, out _));

        _output.WriteLine(refused.Message);
    }

    /// <summary>
    /// A refused layout costs the layout only: the binding is still reported and
    /// the program still generates.
    /// </summary>
    [Fact]
    public void Reflection_RefusedBuffer_StillReportsItsBinding()
    {
        using var compiler = SlangCompiler.Create();
        using SlangSession session = compiler.CreateSession(default);
        using SlangProgram program = Compile(
            session,
            ShaderFixtures.ExistentialSurface(null, true, "Block"),
            new SlangTypeConformance("Impl", "ISurface"));
        SlangReflection reflection = program.Reflection;

        Assert.Equal(1, reflection.DescriptorSetCount);
        Assert.Equal(SlangBindingType.SLANG_BINDING_TYPE_CONSTANT_BUFFER, reflection.Bindings(0)[0].Type);
        Assert.Equal(ShaderFixtures.SpirvMagic, program.Spirv(0)[0]);
    }

    private static SlangProgram Compile(
        SlangSession session,
        string source,
        params SlangTypeConformance[] conformances)
        => session.Compile(new SlangCompileRequest
        {
            ModuleName = "existentialLayout",
            Source = source,
            TypeConformances = conformances,
        });

    /// <summary>Every fixture here declares exactly one binding: the buffer.</summary>
    private static (uint Set, uint Slot) OnlyBinding(SlangReflection reflection)
    {
        Assert.Equal(1, reflection.DescriptorSetCount);

        SlangDescriptorBinding binding = Assert.Single(reflection.Bindings(0).ToArray());

        return (reflection.SetIndex(0), binding.Slot);
    }

    /// <summary>
    /// The bytes an interface-typed <c>std140</c> block spans: where the payload
    /// starts, plus the last word of the largest payload member.
    /// </summary>
    private static uint BlockExtent(ReadOnlySpan<uint> words)
    {
        List<(string StructName, string MemberName, uint Index, uint Offset)> offsets =
            SpirvDecorations.ReadMemberOffsets(words);

        uint payloadStart = Assert.Single(offsets, static m => m.StructName == "Tuple_std140" && m.Index == 2).Offset;
        uint lastPayloadWord = offsets.Where(static m => m.StructName == "_std140").Max(static m => m.Offset);

        return payloadStart + lastPayloadWord + 4;
    }
}
