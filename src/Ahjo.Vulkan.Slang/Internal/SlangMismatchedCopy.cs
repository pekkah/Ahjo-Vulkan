namespace Ahjo.Vulkan.Slang.Internal;

/// <summary>
/// Finds an <c>OpCopyLogical</c> between types that do not logically match,
/// which SPIR-V does not allow.
/// </summary>
/// <remarks>
/// <para>This recognises one defect, not SPIR-V validity in general. On
/// <c>v2026.22</c>, reading an interface-typed field from an element of an
/// <c>RWStructuredBuffer</c> or <c>RasterizerOrderedStructuredBuffer</c> makes
/// Slang copy the stored value as if it were the concrete type, with no
/// diagnostic and a successful result code (issue #255, design spec E16). An
/// interface value in a struct nested inside a constant buffer or parameter
/// block, read into a local and reassigned, matches the same predicate. The
/// rule goes away with the check in <c>SlangProgram</c>; the retirement
/// condition is in
/// <c>docs/upstream/slang-rwstructuredbuffer-interface-copy.md</c>.</para>
/// <para>The predicate is the one measured against <c>spirv-val</c> (spec E16).
/// It is separate from <see cref="SlangOpaqueBitcast"/> on purpose: neither rule
/// is to be widened into the other.</para>
/// <para>A copy between two arrays sized by one specialization constant is
/// reported too; SPIR-V allows it, but the modules <c>v2026.22</c> generates for
/// such arrays in buffers are invalid (spec E30).</para>
/// </remarks>
internal static class SlangMismatchedCopy
{
    private const int HeaderWords = 5;
    private const int MaxMatchDepth = 64;

    private const uint OpUndef = 1;
    private const uint OpTypeArray = 28;
    private const uint OpTypeStruct = 30;
    private const uint OpConstant = 43;
    private const uint OpConstantComposite = 44;
    private const uint OpConstantNull = 46;
    private const uint OpFunctionParameter = 55;
    private const uint OpFunctionCall = 57;
    private const uint OpLoad = 61;
    private const uint OpCompositeConstruct = 80;
    private const uint OpCompositeExtract = 81;
    private const uint OpCompositeInsert = 82;
    private const uint OpCopyObject = 83;
    private const uint OpSelect = 169;
    private const uint OpPhi = 245;
    private const uint OpCopyLogical = 400;

    /// <summary>
    /// Reports the first <c>OpCopyLogical</c> in <paramref name="words"/> whose
    /// result type is not a struct or array, or whose operand's type is the
    /// result type itself or does not logically match it.
    /// </summary>
    /// <param name="words">A SPIR-V module, header included.</param>
    /// <param name="resultId">The copy's result id, or <c>0</c>.</param>
    /// <remarks>
    /// <para>An operand defined by an instruction this walk does not record is
    /// not reported when the result type is a struct or an array.</para>
    /// <para>Never throws: a truncated module, or an instruction whose word count
    /// is zero or runs past the end, ends the walk.</para>
    /// </remarks>
    internal static bool TryFind(ReadOnlySpan<uint> words, out uint resultId)
    {
        resultId = 0;

        if (words.Length < HeaderWords)
        {
            return false;
        }

        var types = new TypeTable();

        // Value id -> its type id, for the instructions listed below only.
        var valueTypes = new Dictionary<uint, uint>();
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
            uint opcode = header & 0xFFFF;

            switch (opcode)
            {
                // Operands: result id, element type, length id.
                case OpTypeArray when operands.Length >= 3:
                    types.Arrays[operands[0]] = (operands[1], operands[2]);

                    break;

                // Operands: result id, member types.
                case OpTypeStruct when operands.Length >= 1:
                    types.Structs[operands[0]] = operands[1..].ToArray();

                    break;

                // Value instructions. Operands: result type, result id, ...
                case OpUndef
                    or OpConstant
                    or OpConstantComposite
                    or OpConstantNull
                    or OpFunctionParameter
                    or OpFunctionCall
                    or OpLoad
                    or OpCompositeConstruct
                    or OpCompositeExtract
                    or OpCompositeInsert
                    or OpCopyObject
                    or OpSelect
                    or OpPhi
                    or OpCopyLogical
                    when operands.Length >= 2:
                    valueTypes[operands[1]] = operands[0];

                    // An array length: one or two words of literal.
                    if (opcode == OpConstant && operands.Length >= 3)
                    {
                        ulong high = operands.Length >= 4 ? operands[3] : 0;

                        types.Constants[operands[1]] = operands[2] | (high << 32);
                    }

                    // Operands: result type, result id, operand.
                    if (opcode == OpCopyLogical && operands.Length >= 3 && IsMismatch(types, valueTypes, operands))
                    {
                        resultId = operands[1];

                        return true;
                    }

                    break;

                default:
                    break;
            }

            offset += wordCount;
        }

        return false;
    }

    private static bool IsMismatch(TypeTable types, Dictionary<uint, uint> valueTypes, ReadOnlySpan<uint> operands)
    {
        uint resultType = operands[0];

        if (!types.Arrays.ContainsKey(resultType) && !types.Structs.ContainsKey(resultType))
        {
            return true;
        }

        return valueTypes.TryGetValue(operands[2], out uint operandType)
            && (operandType == resultType || !types.LogicallyMatch(resultType, operandType, depth: 0));
    }

    /// <summary>
    /// The array and struct declarations seen so far, and the constants that give
    /// array lengths.
    /// </summary>
    private sealed class TypeTable
    {
        public Dictionary<uint, (uint Element, uint Length)> Arrays { get; } = [];

        public Dictionary<uint, uint[]> Structs { get; } = [];

        public Dictionary<uint, ulong> Constants { get; } = [];

        /// <summary>
        /// SPIR-V's "logically match" for two different type ids: both arrays
        /// with equal constant lengths, or both structs with the same number of
        /// members, and each element or member pair identical or itself
        /// logically matching. Any other type matches only itself.
        /// </summary>
        public bool LogicallyMatch(uint left, uint right, int depth)
        {
            if (depth > MaxMatchDepth)
            {
                return false;
            }

            if (Arrays.TryGetValue(left, out (uint Element, uint Length) first))
            {
                return Arrays.TryGetValue(right, out (uint Element, uint Length) second)
                    && Constants.TryGetValue(first.Length, out ulong firstLength)
                    && Constants.TryGetValue(second.Length, out ulong secondLength)
                    && firstLength == secondLength
                    && MatchOrIdentical(first.Element, second.Element, depth);
            }

            if (!Structs.TryGetValue(left, out uint[]? members)
                || !Structs.TryGetValue(right, out uint[]? others)
                || members.Length != others.Length)
            {
                return false;
            }

            for (int i = 0; i < members.Length; i++)
            {
                if (!MatchOrIdentical(members[i], others[i], depth))
                {
                    return false;
                }
            }

            return true;
        }

        private bool MatchOrIdentical(uint left, uint right, int depth)
            => left == right || LogicallyMatch(left, right, depth + 1);
    }
}
