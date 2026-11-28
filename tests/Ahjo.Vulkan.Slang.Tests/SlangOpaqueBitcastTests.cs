using Ahjo.Vulkan.Slang.Internal;

using Xunit;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// The predicate behind the invalid-module guard (#255), over hand-built word
/// arrays. No compiler is created here.
/// </summary>
public sealed class SlangOpaqueBitcastTests
{
    private const uint OpTypeInt = 21;
    private const uint OpTypeImage = 25;
    private const uint OpTypeSampler = 26;
    private const uint OpTypeSampledImage = 27;
    private const uint OpTypePointer = 32;
    private const uint OpBitcast = 124;
    private const uint OpTypeAccelerationStructureKHR = 5341;

    private const uint StorageClassStorageBuffer = 12;
    private const uint StorageClassPhysicalStorageBuffer = 5349;

    private const uint TypeId = 10;
    private const uint SourceId = 11;
    private const uint ResultId = 42;

    [Theory]
    [InlineData(OpTypeImage, new uint[] { 1, 1, 0, 0, 0, 1, 0 }, "an OpTypeImage")]
    [InlineData(OpTypeSampler, new uint[] { }, "an OpTypeSampler")]
    [InlineData(OpTypeSampledImage, new uint[] { 9 }, "an OpTypeSampledImage")]
    [InlineData(OpTypeAccelerationStructureKHR, new uint[] { }, "an OpTypeAccelerationStructureKHR")]
    [InlineData(OpTypePointer, new uint[] { StorageClassStorageBuffer, 9 }, "a logical pointer")]
    public void TryFind_BitcastToForbiddenType_ReportsIt(uint opcode, uint[] trailingOperands, string expected)
    {
        uint[] words = Module(
            Instruction(opcode, [TypeId, .. trailingOperands]),
            Bitcast());

        Assert.True(SlangOpaqueBitcast.TryFind(words, out uint resultId, out string produced));
        Assert.Equal(ResultId, resultId);
        Assert.Equal(expected, produced);
    }

    [Fact]
    public void TryFind_PhysicalStorageBufferPointer_IsNotFound()
        => AssertNotFound(Module(
            Instruction(OpTypePointer, TypeId, StorageClassPhysicalStorageBuffer, 9),
            Bitcast()));

    [Fact]
    public void TryFind_BitcastToInteger_IsNotFound()
        => AssertNotFound(Module(
            Instruction(OpTypeInt, TypeId, 32, 0),
            Bitcast()));

    [Fact]
    public void TryFind_ImageTypeWithoutBitcast_IsNotFound()
        => AssertNotFound(Module(ImageType()));

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void TryFind_ShorterThanAHeader_IsNotFound(int length)
        => AssertNotFound(Module()[..length]);

    /// <summary>
    /// The zero word count comes first and a matching pair follows, so a walk
    /// that stepped past it would report a match (and one that did not step at
    /// all would never return).
    /// </summary>
    [Fact]
    public void TryFind_ZeroWordCount_StopsTheWalk()
        => AssertNotFound(Module(
            [OpTypeInt],
            ImageType(),
            Bitcast()));

    /// <summary>
    /// The cast claims one word more than the span holds. Its operands are all
    /// there, so a walk that clamped the count would report a match.
    /// </summary>
    [Fact]
    public void TryFind_InstructionOverrunningTheSpan_StopsTheWalk()
    {
        uint[] cast = Bitcast();

        cast[0] = ((uint)(cast.Length + 1) << 16) | OpBitcast;

        AssertNotFound(Module(ImageType(), cast));
    }

    private static void AssertNotFound(uint[] words)
    {
        Assert.False(SlangOpaqueBitcast.TryFind(words, out uint resultId, out string produced));
        Assert.Equal(0u, resultId);
        Assert.Equal(string.Empty, produced);
    }

    private static uint[] ImageType() => Instruction(OpTypeImage, TypeId, 1, 1, 0, 0, 0, 1, 0);

    private static uint[] Bitcast() => Instruction(OpBitcast, TypeId, ResultId, SourceId);

    private static uint[] Instruction(uint opcode, params uint[] operands)
        => [((uint)(operands.Length + 1) << 16) | opcode, .. operands];

    /// <summary>A SPIR-V header followed by <paramref name="instructions"/>.</summary>
    private static uint[] Module(params uint[][] instructions)
    {
        List<uint> words = [ShaderFixtures.SpirvMagic, 0x00010500, 0, 100, 0];

        foreach (uint[] instruction in instructions)
        {
            words.AddRange(instruction);
        }

        return [.. words];
    }
}
