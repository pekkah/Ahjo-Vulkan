namespace Ahjo.Vulkan.Slang.Internal;

/// <summary>
/// Finds an <c>OpBitcast</c> whose result type is opaque or a logical pointer,
/// which SPIR-V does not allow.
/// </summary>
/// <remarks>
/// <para>This recognises one defect, not SPIR-V validity in general. On
/// <c>v2026.22</c>, an interface implementation that holds a resource and is the
/// only type conformance in a program makes Slang pack the resource into the
/// existential value buffer as integers and cast them back, with no diagnostic
/// and a successful result code (issue #255, design spec E2). The rule goes away
/// with the guard in <c>SlangProgram.Spirv</c>; the retirement condition is in
/// <c>docs/upstream/slang-singleton-conformance-opaque-bitcast.md</c>.</para>
/// <para>The set of result types is the one measured against <c>spirv-val</c>
/// (spec E8). <c>OpTypeUntypedPointerKHR</c> and every other type opcode are
/// deliberately not in it: do not widen it without measuring again.</para>
/// </remarks>
internal static class SlangOpaqueBitcast
{
    private const int HeaderWords = 5;

    private const uint OpTypeImage = 25;
    private const uint OpTypeSampler = 26;
    private const uint OpTypeSampledImage = 27;
    private const uint OpTypePointer = 32;
    private const uint OpBitcast = 124;
    private const uint OpTypeAccelerationStructureKHR = 5341;

    private const uint StorageClassPhysicalStorageBuffer = 5349;

    /// <summary>
    /// Reports the first <c>OpBitcast</c> in <paramref name="words"/> that
    /// yields an opaque type or a logical pointer.
    /// </summary>
    /// <param name="words">A SPIR-V module, header included.</param>
    /// <param name="resultId">The cast's result id, or <c>0</c>.</param>
    /// <param name="produced">
    /// What the cast yields, worded to complete "yields …", or
    /// <see cref="string.Empty"/>.
    /// </param>
    /// <remarks>
    /// Never throws: a truncated module, or an instruction whose word count is
    /// zero or runs past the end, ends the walk.
    /// </remarks>
    internal static bool TryFind(ReadOnlySpan<uint> words, out uint resultId, out string produced)
    {
        resultId = 0;
        produced = string.Empty;

        if (words.Length < HeaderWords)
        {
            return false;
        }

        // Type id -> what it is. SPIR-V declares every type before the first
        // function body, so one pass sees a type before any cast to it.
        var forbidden = new Dictionary<uint, string>();
        int offset = HeaderWords;

        while (offset < words.Length)
        {
            uint header = words[offset];
            int wordCount = (int)(header >> 16);

            if (wordCount == 0 || wordCount > words.Length - offset)
            {
                break;
            }

            ReadOnlySpan<uint> operands = words.Slice(offset + 1, wordCount - 1);

            switch (header & 0xFFFF)
            {
                case OpTypeImage when operands.Length >= 1:
                    forbidden[operands[0]] = "an OpTypeImage";

                    break;

                case OpTypeSampler when operands.Length >= 1:
                    forbidden[operands[0]] = "an OpTypeSampler";

                    break;

                case OpTypeSampledImage when operands.Length >= 1:
                    forbidden[operands[0]] = "an OpTypeSampledImage";

                    break;

                case OpTypeAccelerationStructureKHR when operands.Length >= 1:
                    forbidden[operands[0]] = "an OpTypeAccelerationStructureKHR";

                    break;

                // Operands: result id, storage class, pointee type.
                case OpTypePointer when operands.Length >= 3 && operands[1] != StorageClassPhysicalStorageBuffer:
                    forbidden[operands[0]] = "a logical pointer";

                    break;

                // Operands: result type, result id, operand.
                case OpBitcast when operands.Length >= 3 && forbidden.TryGetValue(operands[0], out string? kind):
                    resultId = operands[1];
                    produced = kind;

                    return true;

                default:
                    break;
            }

            offset += wordCount;
        }

        return false;
    }
}
