using Ahjo.Vulkan.Slang.Native;

namespace Ahjo.Vulkan.Slang.Internal;

/// <summary>
/// Reads the descriptors one module declares in Slang's bindless set.
/// </summary>
/// <remarks>
/// <para>The module is the only source for this. Slang reserves the set index
/// whether or not a handle is used, its usage metadata is also true for handles
/// that bind no set, and a handle built from raw bits appears in no declared
/// type (#255, design spec E13). The variables are found by their
/// <c>DescriptorSet</c> decoration, not by name.</para>
/// <para>A pointee this does not know is refused: a guessed descriptor type
/// builds a layout that does not match the shader.</para>
/// </remarks>
internal static class SlangDescriptorHeap
{
    private const int HeaderWords = 5;
    private const int MaxArrayDepth = 32;

    private const uint OpTypeImage = 25;
    private const uint OpTypeSampler = 26;
    private const uint OpTypeSampledImage = 27;
    private const uint OpTypeArray = 28;
    private const uint OpTypeRuntimeArray = 29;
    private const uint OpTypeStruct = 30;
    private const uint OpTypePointer = 32;
    private const uint OpVariable = 59;
    private const uint OpDecorate = 71;
    private const uint OpTypeAccelerationStructureKHR = 5341;

    private const uint DecorationBufferBlock = 3;
    private const uint DecorationBinding = 33;
    private const uint DecorationDescriptorSet = 34;

    private const uint StorageClassStorageBuffer = 12;

    private const uint DimBuffer = 5;
    private const uint DimSubpassData = 6;

    private const uint SampledWithSampler = 1;
    private const uint SampledAsStorage = 2;

    /// <summary>
    /// Adds <paramref name="stage"/> to the entry of every <c>(binding, type)</c>
    /// the module declares in descriptor set <paramref name="set"/>.
    /// </summary>
    /// <param name="words">A SPIR-V module, header included.</param>
    /// <param name="set">The set to read.</param>
    /// <param name="stage">The stage the module was generated for.</param>
    /// <param name="into">The entries accumulated across modules.</param>
    /// <remarks>
    /// A truncated module, or an instruction whose word count is zero or runs
    /// past the end, ends the walk without an exception.
    /// </remarks>
    /// <exception cref="NotSupportedException">
    /// A variable in the set has a type with no known descriptor type, including
    /// an image whose <c>Sampled</c> operand does not say how it is used.
    /// </exception>
    internal static void Collect(
        ReadOnlySpan<uint> words,
        uint set,
        ShaderStages stage,
        SortedDictionary<(uint Slot, SlangBindingType Type), ShaderStages> into)
    {
        if (words.Length < HeaderWords)
        {
            return;
        }

        var sets = new Dictionary<uint, uint>();
        var bindings = new Dictionary<uint, uint>();
        var bufferBlocks = new HashSet<uint>();
        var structs = new HashSet<uint>();
        var arrayElements = new Dictionary<uint, uint>();
        var pointees = new Dictionary<uint, uint>();
        var variables = new List<(uint Id, uint PointerType, uint StorageClass)>();

        // Type id -> the descriptor type of a non-struct pointee.
        var opaque = new Dictionary<uint, SlangBindingType>();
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
                // Operands: target, decoration, value.
                case OpDecorate when operands.Length >= 3 && operands[1] == DecorationDescriptorSet:
                    sets[operands[0]] = operands[2];

                    break;

                case OpDecorate when operands.Length >= 3 && operands[1] == DecorationBinding:
                    bindings[operands[0]] = operands[2];

                    break;

                case OpDecorate when operands.Length >= 2 && operands[1] == DecorationBufferBlock:
                    bufferBlocks.Add(operands[0]);

                    break;

                // Operands: result id, sampled type, Dim, depth, arrayed, MS,
                // Sampled, format.
                case OpTypeImage when operands.Length >= 7 && operands[6] is SampledWithSampler or SampledAsStorage:
                    opaque[operands[0]] = ClassifyImage(operands[2], storage: operands[6] == SampledAsStorage);

                    break;

                case OpTypeSampler when operands.Length >= 1:
                    opaque[operands[0]] = SlangBindingType.SLANG_BINDING_TYPE_SAMPLER;

                    break;

                case OpTypeSampledImage when operands.Length >= 1:
                    opaque[operands[0]] = SlangBindingType.SLANG_BINDING_TYPE_COMBINED_TEXTURE_SAMPLER;

                    break;

                case OpTypeAccelerationStructureKHR when operands.Length >= 1:
                    opaque[operands[0]] = SlangBindingType.SLANG_BINDING_TYPE_RAY_TRACING_ACCELERATION_STRUCTURE;

                    break;

                case OpTypeArray or OpTypeRuntimeArray when operands.Length >= 2:
                    arrayElements[operands[0]] = operands[1];

                    break;

                case OpTypeStruct when operands.Length >= 1:
                    structs.Add(operands[0]);

                    break;

                // Operands: result id, storage class, pointee type.
                case OpTypePointer when operands.Length >= 3:
                    pointees[operands[0]] = operands[2];

                    break;

                // Operands: result type, result id, storage class.
                case OpVariable when operands.Length >= 3:
                    variables.Add((operands[1], operands[0], operands[2]));

                    break;

                default:
                    break;
            }

            offset += wordCount;
        }

        foreach ((uint id, uint pointerType, uint storageClass) in variables)
        {
            if (!sets.TryGetValue(id, out uint declared)
                || declared != set
                || !bindings.TryGetValue(id, out uint binding))
            {
                continue;
            }

            SlangBindingType type = default;
            bool known = false;

            if (pointees.TryGetValue(pointerType, out uint pointee))
            {
                for (int depth = 0; depth < MaxArrayDepth && arrayElements.TryGetValue(pointee, out uint element); depth++)
                {
                    pointee = element;
                }

                if (structs.Contains(pointee))
                {
                    type = storageClass == StorageClassStorageBuffer || bufferBlocks.Contains(pointee)
                        ? SlangBindingType.SLANG_BINDING_TYPE_RAW_BUFFER
                        : SlangBindingType.SLANG_BINDING_TYPE_CONSTANT_BUFFER;
                    known = true;
                }
                else
                {
                    known = opaque.TryGetValue(pointee, out type);
                }
            }

            if (!known)
            {
                throw new NotSupportedException(
                    $"Descriptor heap variable %{id} (set {set}, binding {binding}) has a type this package cannot "
                    + "map to a descriptor type, so the heap's layout cannot be reported.");
            }

            into[(binding, type)] = into.GetValueOrDefault((binding, type)) | stage;
        }
    }

    private static SlangBindingType ClassifyImage(uint dim, bool storage) => dim switch
    {
        DimBuffer => storage
            ? SlangBindingType.SLANG_BINDING_TYPE_MUTABLE_TYPED_BUFFER
            : SlangBindingType.SLANG_BINDING_TYPE_TYPED_BUFFER,
        DimSubpassData => SlangBindingType.SLANG_BINDING_TYPE_INPUT_RENDER_TARGET,
        _ => storage
            // "TETURE" is the spelling in slang.h.
            ? SlangBindingType.SLANG_BINDING_TYPE_MUTABLE_TETURE
            : SlangBindingType.SLANG_BINDING_TYPE_TEXTURE,
    };
}
