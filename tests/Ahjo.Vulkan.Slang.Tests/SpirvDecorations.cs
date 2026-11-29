using Ahjo.Vulkan.Native;

namespace Ahjo.Vulkan.Slang.Tests;

/// <summary>
/// Ground truth for the reflection suite: the <c>OpDecorate</c> instructions in
/// the module Slang actually emitted.
/// </summary>
/// <remarks>
/// <para>Reflection agreeing with itself proves nothing. Every claim this
/// package makes about a descriptor set number, a binding number or a vertex
/// input location is a claim about what the driver will see, and the only
/// artifact that carries that is the SPIR-V. So the load-bearing reflection
/// tests assert against decorations read out of the blob rather than against
/// numbers reflection reported.</para>
/// <para>This is a decoration reader, not a SPIR-V parser: it walks the
/// instruction stream by word count and picks out the opcodes it needs — the
/// naming and decoration opcodes (<c>DescriptorSet</c>, <c>Binding</c>,
/// <c>Location</c>, <c>Offset</c>, and for
/// <see cref="ReadMatrixMembers"/> <c>RowMajor</c>, <c>ColMajor</c> and
/// <c>MatrixStride</c>), the array and struct types with <c>ArrayStride</c> for
/// <see cref="ReadArrayStrides"/>, plus, for
/// <see cref="ReadAbortMessageLayout"/>, the scalar, vector, array and struct
/// type opcodes, <c>OpConstant</c> / <c>OpConstantComposite</c> and
/// <c>OpAbortKHR</c>. Anything else it steps over.</para>
/// </remarks>
internal static class SpirvDecorations
{
    private const uint Magic = 0x07230203;
    private const int HeaderWords = 5;

    private const uint OpName = 5;
    private const uint OpMemberName = 6;
    private const uint OpEntryPoint = 15;
    private const uint OpTypeInt = 21;
    private const uint OpTypeFloat = 22;
    private const uint OpTypeVector = 23;
    private const uint OpTypeArray = 28;
    private const uint OpTypeRuntimeArray = 29;
    private const uint OpTypeStruct = 30;
    private const uint OpConstant = 43;
    private const uint OpConstantComposite = 44;
    private const uint OpVariable = 59;
    private const uint OpDecorate = 71;
    private const uint OpMemberDecorate = 72;
    private const uint OpAbortKHR = 5121;

    private const uint DecorationRowMajor = 4;
    private const uint DecorationColMajor = 5;
    private const uint DecorationArrayStride = 6;
    private const uint DecorationMatrixStride = 7;
    private const uint DecorationLocation = 30;
    private const uint DecorationBinding = 33;
    private const uint DecorationDescriptorSet = 34;
    private const uint DecorationOffset = 35;

    private const uint StorageClassInput = 1;

    /// <summary>
    /// Every <c>(set, binding)</c> pair the module decorates, with the
    /// <c>OpName</c> of the variable it belongs to.
    /// </summary>
    /// <remarks>
    /// Per-entry-point SPIR-V contains only what that entry point uses, so this
    /// is a subset of what the program declares — which is the right direction
    /// for the assertion "everything the shader binds is something reflection
    /// reported".
    /// </remarks>
    public static List<(uint Set, uint Binding, string Name)> ReadDescriptorBindings(ReadOnlySpan<uint> words)
    {
        Dictionary<uint, string> names = ReadNames(words);
        var sets = new Dictionary<uint, uint>();
        var bindings = new Dictionary<uint, uint>();

        foreach (Instruction instruction in Instructions(words))
        {
            if (instruction.Opcode != OpDecorate || instruction.Operands.Length < 3)
            {
                continue;
            }

            switch (instruction.Operands[1])
            {
                case DecorationDescriptorSet:
                    sets[instruction.Operands[0]] = instruction.Operands[2];

                    break;

                case DecorationBinding:
                    bindings[instruction.Operands[0]] = instruction.Operands[2];

                    break;

                default:
                    break;
            }
        }

        var result = new List<(uint, uint, string)>();

        foreach ((uint id, uint set) in sets)
        {
            if (bindings.TryGetValue(id, out uint binding))
            {
                result.Add((set, binding, names.TryGetValue(id, out string? name) ? name : $"<id {id}>"));
            }
        }

        result.Sort(static (a, b) => a.Item1 != b.Item1
            ? a.Item1.CompareTo(b.Item1)
            : a.Item2.CompareTo(b.Item2));

        return result;
    }

    /// <summary>
    /// Every <c>Location</c> decoration on an <b>input</b> variable, ascending
    /// by location — what a vertex stage's
    /// <c>VkVertexInputAttributeDescription.Location</c> values have to match.
    /// </summary>
    /// <remarks>
    /// Filtering on the <c>Input</c> storage class is not optional: a vertex
    /// stage's outputs carry <c>Location</c> decorations from the same
    /// numbering space, so a reader that ignored storage class would report an
    /// output at location 0 and an input at location 0 as the same thing.
    /// Built-ins (<c>SV_Position</c> and friends) carry <c>BuiltIn</c> rather
    /// than <c>Location</c> and drop out for free.
    /// </remarks>
    public static List<(uint Location, string Name)> ReadInputLocations(ReadOnlySpan<uint> words)
    {
        Dictionary<uint, string> names = ReadNames(words);
        var locations = new Dictionary<uint, uint>();
        var inputs = new HashSet<uint>();

        foreach (Instruction instruction in Instructions(words))
        {
            if (instruction.Opcode == OpDecorate
                && instruction.Operands.Length >= 3
                && instruction.Operands[1] == DecorationLocation)
            {
                locations[instruction.Operands[0]] = instruction.Operands[2];
            }
            else if (instruction.Opcode == OpVariable
                && instruction.Operands.Length >= 3
                && instruction.Operands[2] == StorageClassInput)
            {
                inputs.Add(instruction.Operands[1]);
            }
        }

        var result = new List<(uint, string)>();

        foreach ((uint id, uint location) in locations)
        {
            if (inputs.Contains(id))
            {
                result.Add((location, names.TryGetValue(id, out string? name) ? name : $"<id {id}>"));
            }
        }

        result.Sort(static (a, b) => a.Item1.CompareTo(b.Item1));

        return result;
    }

    /// <summary>
    /// Every <c>OpMemberDecorate … Offset</c> in the module, with the struct's
    /// <c>OpName</c> and the member's <c>OpMemberName</c> when the module
    /// carries them.
    /// </summary>
    /// <remarks>
    /// <para><b>This is the oracle issue #175 exists for.</b> The suite could
    /// read member offsets back out of reflection and compare them to
    /// themselves; that is what let a <c>float2</c> → <c>float4</c> widening
    /// pass a 97-test suite untouched. A byte offset is a claim about what the
    /// driver will read, and the only artifact carrying that is the SPIR-V.</para>
    /// <para>Offsets here are <b>struct-relative</b>, the way SPIR-V states
    /// them: a member of a nested struct is decorated relative to that struct,
    /// not to the buffer. <c>SlangBufferMember.Offset</c> is buffer-absolute,
    /// so a comparison subtracts the parent's offset.</para>
    /// <para>Measured on <c>v2026.14.1</c> / win-x64: Slang <b>does</b> emit
    /// <c>OpMemberName</c> for these fixtures, so members are matched by name.
    /// The pre-committed fallback — comparing the ordered offset sequence of
    /// the struct whose member count matches — was not needed; if a future
    /// Slang stops emitting them, <c>MemberName</c> comes back empty and that
    /// is the signal to switch.</para>
    /// </remarks>
    public static List<(string StructName, string MemberName, uint Index, uint Offset)> ReadMemberOffsets(
        ReadOnlySpan<uint> words)
    {
        Dictionary<uint, string> names = ReadNames(words);
        var memberNames = new Dictionary<(uint Type, uint Index), string>();

        foreach (Instruction instruction in Instructions(words))
        {
            if (instruction.Opcode == OpMemberName && instruction.Operands.Length >= 3)
            {
                memberNames[(instruction.Operands[0], instruction.Operands[1])] =
                    ReadLiteralString(instruction.Operands[2..]);
            }
        }

        var result = new List<(string, string, uint, uint)>();

        foreach (Instruction instruction in Instructions(words))
        {
            if (instruction.Opcode != OpMemberDecorate
                || instruction.Operands.Length < 4
                || instruction.Operands[2] != DecorationOffset)
            {
                continue;
            }

            uint type = instruction.Operands[0];
            uint index = instruction.Operands[1];

            result.Add((
                names.TryGetValue(type, out string? structName) ? structName : $"<id {type}>",
                memberNames.TryGetValue((type, index), out string? memberName) ? memberName : string.Empty,
                index,
                instruction.Operands[3]));
        }

        return result;
    }

    /// <summary>
    /// Every struct member that carries <c>MatrixStride</c>, with its
    /// <c>OpMemberName</c>, whether it is decorated <c>RowMajor</c> (rather than
    /// <c>ColMajor</c>), that stride and its <c>Offset</c>.
    /// </summary>
    /// <remarks>
    /// <c>RowMajor</c> and <c>ColMajor</c> here are SPIR-V's words, which are
    /// the inverse of Slang's: see <c>SlangBufferMember.MatrixLayout</c>.
    /// Throws <see cref="InvalidOperationException"/> when such a member lacks a
    /// name, an <c>Offset</c>, or exactly one of <c>RowMajor</c> /
    /// <c>ColMajor</c> — this is test code, where a shape the reader does not
    /// understand should fail loudly.
    /// </remarks>
    public static List<(string MemberName, bool RowMajorDecorated, uint MatrixStride, uint Offset)>
        ReadMatrixMembers(ReadOnlySpan<uint> words)
    {
        var memberNames = new Dictionary<(uint Type, uint Index), string>();
        var strides = new Dictionary<(uint Type, uint Index), uint>();
        var offsets = new Dictionary<(uint Type, uint Index), uint>();
        var rowMajor = new HashSet<(uint Type, uint Index)>();
        var colMajor = new HashSet<(uint Type, uint Index)>();

        foreach (Instruction instruction in Instructions(words))
        {
            ReadOnlySpan<uint> o = instruction.Operands;

            if (instruction.Opcode == OpMemberName && o.Length >= 3)
            {
                memberNames[(o[0], o[1])] = ReadLiteralString(o[2..]);

                continue;
            }

            if (instruction.Opcode != OpMemberDecorate || o.Length < 3)
            {
                continue;
            }

            switch (o[2])
            {
                case DecorationRowMajor:
                    rowMajor.Add((o[0], o[1]));

                    break;

                case DecorationColMajor:
                    colMajor.Add((o[0], o[1]));

                    break;

                case DecorationMatrixStride when o.Length >= 4:
                    strides[(o[0], o[1])] = o[3];

                    break;

                case DecorationOffset when o.Length >= 4:
                    offsets[(o[0], o[1])] = o[3];

                    break;

                default:
                    break;
            }
        }

        var result = new List<(string, bool, uint, uint)>();

        foreach (((uint Type, uint Index) member, uint stride) in strides)
        {
            if (!memberNames.TryGetValue(member, out string? name) || name.Length == 0)
            {
                throw new InvalidOperationException(
                    $"Member {member.Index} of %{member.Type} carries MatrixStride but has no OpMemberName.");
            }

            if (!offsets.TryGetValue(member, out uint offset))
            {
                throw new InvalidOperationException($"Matrix member '{name}' of %{member.Type} has no Offset decoration.");
            }

            bool isRowMajor = rowMajor.Contains(member);

            if (isRowMajor == colMajor.Contains(member))
            {
                throw new InvalidOperationException(
                    $"Matrix member '{name}' of %{member.Type} does not carry exactly one of RowMajor / ColMajor.");
            }

            result.Add((name, isRowMajor, stride, offset));
        }

        return result;
    }

    /// <summary>
    /// Every <c>ArrayStride</c> whose array element is a struct, with the
    /// element struct's <c>OpName</c> — for a structured buffer, the distance
    /// between two elements.
    /// </summary>
    public static List<(string ElementStructName, uint Stride)> ReadArrayStrides(ReadOnlySpan<uint> words)
    {
        Dictionary<uint, string> names = ReadNames(words);
        var structs = new HashSet<uint>();
        var elements = new Dictionary<uint, uint>();
        var strides = new List<(uint Type, uint Stride)>();

        foreach (Instruction instruction in Instructions(words))
        {
            ReadOnlySpan<uint> o = instruction.Operands;

            switch (instruction.Opcode)
            {
                case OpTypeStruct when o.Length >= 1:
                    structs.Add(o[0]);

                    break;

                case OpTypeArray or OpTypeRuntimeArray when o.Length >= 2:
                    elements[o[0]] = o[1];

                    break;

                case OpDecorate when o.Length >= 3 && o[1] == DecorationArrayStride:
                    strides.Add((o[0], o[2]));

                    break;

                default:
                    break;
            }
        }

        var result = new List<(string, uint)>();

        foreach ((uint type, uint stride) in strides)
        {
            if (elements.TryGetValue(type, out uint element) && structs.Contains(element))
            {
                result.Add((names.TryGetValue(element, out string? name) ? name : $"<id {element}>", stride));
            }
        }

        return result;
    }

    /// <summary>
    /// The descriptor type of the variables the module decorates at
    /// <paramref name="set"/> / <paramref name="binding"/>, read from their
    /// pointee types. Fails when they do not agree on one.
    /// </summary>
    public static VkDescriptorType ReadDescriptorType(ReadOnlySpan<uint> words, uint set, uint binding)
    {
        var sets = new HashSet<uint>();
        var bindings = new HashSet<uint>();
        var bufferBlocks = new HashSet<uint>();
        var structs = new HashSet<uint>();
        var arrays = new Dictionary<uint, uint>();
        var pointees = new Dictionary<uint, uint>();
        var opaque = new Dictionary<uint, VkDescriptorType>();
        var variables = new List<(uint Id, uint PointerType, uint StorageClass)>();

        foreach (Instruction instruction in Instructions(words))
        {
            ReadOnlySpan<uint> o = instruction.Operands;

            switch (instruction.Opcode)
            {
                case OpDecorate when o.Length >= 3 && o[1] == DecorationDescriptorSet && o[2] == set:
                    sets.Add(o[0]);

                    break;

                case OpDecorate when o.Length >= 3 && o[1] == DecorationBinding && o[2] == binding:
                    bindings.Add(o[0]);

                    break;

                // BufferBlock.
                case OpDecorate when o.Length >= 2 && o[1] == 3:
                    bufferBlocks.Add(o[0]);

                    break;

                // OpTypeImage: result, sampled type, Dim, depth, arrayed, MS, Sampled.
                case 25 when o.Length >= 7:
                    bool storage = o[6] == 2;

                    opaque[o[0]] = o[2] switch
                    {
                        5 => storage
                            ? VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_TEXEL_BUFFER
                            : VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_TEXEL_BUFFER,
                        6 => VkDescriptorType.VK_DESCRIPTOR_TYPE_INPUT_ATTACHMENT,
                        _ => storage
                            ? VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_IMAGE
                            : VkDescriptorType.VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE,
                    };

                    break;

                // OpTypeSampler, OpTypeSampledImage, OpTypeAccelerationStructureKHR.
                case 26 when o.Length >= 1:
                    opaque[o[0]] = VkDescriptorType.VK_DESCRIPTOR_TYPE_SAMPLER;

                    break;

                case 27 when o.Length >= 1:
                    opaque[o[0]] = VkDescriptorType.VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER;

                    break;

                case 5341 when o.Length >= 1:
                    opaque[o[0]] = VkDescriptorType.VK_DESCRIPTOR_TYPE_ACCELERATION_STRUCTURE_KHR;

                    break;

                case OpTypeStruct when o.Length >= 1:
                    structs.Add(o[0]);

                    break;

                case OpTypeArray or OpTypeRuntimeArray when o.Length >= 2:
                    arrays[o[0]] = o[1];

                    break;

                // OpTypePointer: result, storage class, pointee.
                case 32 when o.Length >= 3:
                    pointees[o[0]] = o[2];

                    break;

                // OpVariable: result type, result, storage class.
                case 59 when o.Length >= 3:
                    variables.Add((o[1], o[0], o[2]));

                    break;

                default:
                    break;
            }
        }

        var found = new HashSet<VkDescriptorType>();

        foreach ((uint id, uint pointerType, uint storageClass) in variables)
        {
            if (!sets.Contains(id) || !bindings.Contains(id))
            {
                continue;
            }

            uint pointee = pointees[pointerType];

            while (arrays.TryGetValue(pointee, out uint element))
            {
                pointee = element;
            }

            // StorageBuffer is storage class 12.
            found.Add(structs.Contains(pointee)
                ? storageClass == 12 || bufferBlocks.Contains(pointee)
                    ? VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_BUFFER
                    : VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER
                : opaque[pointee]);
        }

        return found.Count == 1
            ? found.First()
            : throw new InvalidOperationException(
                $"({set}, {binding}) has {found.Count} descriptor types in this module.");
    }

    /// <summary>
    /// The name of every <c>OpEntryPoint</c> in the module — what
    /// <c>VkPipelineShaderStageCreateInfo.pName</c> has to match.
    /// </summary>
    public static List<string> ReadEntryPointNames(ReadOnlySpan<uint> words)
    {
        var result = new List<string>();

        foreach (Instruction instruction in Instructions(words))
        {
            if (instruction.Opcode == OpEntryPoint && instruction.Operands.Length >= 3)
            {
                result.Add(ReadLiteralString(instruction.Operands[2..]));
            }
        }

        return result;
    }

    /// <summary>
    /// The message type of the module's single <c>OpAbortKHR</c>, as the
    /// driver will lay it out: member 0's format-string words, and for every
    /// later member its <c>Offset</c> decoration and scalar shape.
    /// </summary>
    /// <remarks>
    /// <para>This is the oracle the Slang abort decoder is pinned to (spec
    /// Part C.5): <c>SlangAbortMessage</c> computes offsets from the format
    /// alone, and only the SPIR-V says what the compiler actually emitted.</para>
    /// <para>Throws <see cref="InvalidOperationException"/> naming what is
    /// missing — this is test code, where a shape the reader does not
    /// understand should fail loudly.</para>
    /// </remarks>
    public static (uint[] FormatWords, List<(uint Offset, int Width, bool Float, bool Signed, int Components)> Args)
        ReadAbortMessageLayout(ReadOnlySpan<uint> words)
    {
        var ints = new Dictionary<uint, (int Width, bool Signed)>();
        var floats = new Dictionary<uint, int>();
        var vectors = new Dictionary<uint, (uint Component, int Count)>();
        var arrays = new Dictionary<uint, uint>();
        var structs = new Dictionary<uint, uint[]>();
        var constants = new Dictionary<uint, uint>();
        var composites = new List<(uint Type, uint[] Constituents)>();
        var offsets = new Dictionary<(uint Type, uint Index), uint>();
        uint? messageType = null;

        foreach (Instruction instruction in Instructions(words))
        {
            ReadOnlySpan<uint> o = instruction.Operands;

            switch (instruction.Opcode)
            {
                case OpTypeInt when o.Length >= 3:
                    ints[o[0]] = ((int)o[1], o[2] != 0);

                    break;

                case OpTypeFloat when o.Length >= 2:
                    floats[o[0]] = (int)o[1];

                    break;

                case OpTypeVector when o.Length >= 3:
                    vectors[o[0]] = (o[1], (int)o[2]);

                    break;

                case OpTypeArray when o.Length >= 3:
                    arrays[o[0]] = o[1];

                    break;

                case OpTypeStruct when o.Length >= 1:
                    structs[o[0]] = o[1..].ToArray();

                    break;

                case OpConstant when o.Length >= 3:
                    constants[o[1]] = o[2];

                    break;

                case OpConstantComposite when o.Length >= 2:
                    composites.Add((o[0], o[2..].ToArray()));

                    break;

                case OpMemberDecorate when o.Length >= 4 && o[2] == DecorationOffset:
                    offsets[(o[0], o[1])] = o[3];

                    break;

                case OpAbortKHR when o.Length >= 1:
                    if (messageType is not null)
                    {
                        throw new InvalidOperationException("The module has more than one OpAbortKHR.");
                    }

                    messageType = o[0];

                    break;

                default:
                    break;
            }
        }

        if (messageType is not uint message)
        {
            throw new InvalidOperationException("The module has no OpAbortKHR.");
        }

        if (!structs.TryGetValue(message, out uint[]? members) || members.Length == 0)
        {
            throw new InvalidOperationException($"OpAbortKHR's message type %{message} is not an OpTypeStruct with members.");
        }

        uint arrayType = members[0];

        if (!arrays.TryGetValue(arrayType, out uint element)
            || !ints.TryGetValue(element, out (int Width, bool Signed) elementInt)
            || elementInt.Width != 32)
        {
            throw new InvalidOperationException($"Member 0 of %{message} is not an OpTypeArray of a 32-bit OpTypeInt.");
        }

        uint[]? formatIds = null;

        foreach ((uint type, uint[] constituents) in composites)
        {
            if (type == arrayType)
            {
                formatIds = constituents;

                break;
            }
        }

        if (formatIds is null)
        {
            throw new InvalidOperationException($"No OpConstantComposite of the format array type %{arrayType}.");
        }

        var formatWords = new uint[formatIds.Length];

        for (int i = 0; i < formatIds.Length; i++)
        {
            if (!constants.TryGetValue(formatIds[i], out formatWords[i]))
            {
                throw new InvalidOperationException($"Format word {i} (%{formatIds[i]}) is not an OpConstant.");
            }
        }

        var args = new List<(uint, int, bool, bool, int)>();

        for (uint m = 1; m < members.Length; m++)
        {
            if (!offsets.TryGetValue((message, m), out uint offset))
            {
                throw new InvalidOperationException($"Member {m} of %{message} has no Offset decoration.");
            }

            uint scalar = members[m];
            int components = 1;

            if (vectors.TryGetValue(scalar, out (uint Component, int Count) vector))
            {
                scalar = vector.Component;
                components = vector.Count;
            }

            if (ints.TryGetValue(scalar, out (int Width, bool Signed) integer))
            {
                args.Add((offset, integer.Width, false, integer.Signed, components));
            }
            else if (floats.TryGetValue(scalar, out int floatWidth))
            {
                args.Add((offset, floatWidth, true, true, components));
            }
            else
            {
                throw new InvalidOperationException(
                    $"Member {m} of %{message} (type %{members[m]}) is not a scalar or vector of OpTypeInt / OpTypeFloat.");
            }
        }

        return (formatWords, args);
    }

    private static Dictionary<uint, string> ReadNames(ReadOnlySpan<uint> words)
    {
        var names = new Dictionary<uint, string>();

        foreach (Instruction instruction in Instructions(words))
        {
            if (instruction.Opcode == OpName && instruction.Operands.Length >= 2)
            {
                names[instruction.Operands[0]] = ReadLiteralString(instruction.Operands[1..]);
            }
        }

        return names;
    }

    /// <summary>
    /// A SPIR-V literal string: UTF-8 packed four bytes per word, little-endian
    /// within the word, null-terminated and zero-padded to a word boundary.
    /// </summary>
    private static string ReadLiteralString(ReadOnlySpan<uint> words)
    {
        Span<byte> bytes = stackalloc byte[words.Length * 4];

        for (int i = 0; i < words.Length; i++)
        {
            uint word = words[i];

            bytes[(i * 4) + 0] = (byte)word;
            bytes[(i * 4) + 1] = (byte)(word >> 8);
            bytes[(i * 4) + 2] = (byte)(word >> 16);
            bytes[(i * 4) + 3] = (byte)(word >> 24);
        }

        int end = bytes.IndexOf((byte)0);

        return System.Text.Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }

    private static InstructionEnumerator Instructions(ReadOnlySpan<uint> words) => new(words);

    /// <summary>One instruction: its opcode and its operand words.</summary>
    private readonly ref struct Instruction(uint opcode, ReadOnlySpan<uint> operands)
    {
        public uint Opcode { get; } = opcode;

        public ReadOnlySpan<uint> Operands { get; } = operands;
    }

    /// <summary>
    /// Walks the instruction stream. A <c>ref struct</c> enumerator so the
    /// <c>foreach</c> can hand out <see cref="ReadOnlySpan{T}"/> operands
    /// without copying.
    /// </summary>
    private ref struct InstructionEnumerator
    {
        private readonly ReadOnlySpan<uint> _words;
        private int _offset;

        public InstructionEnumerator(ReadOnlySpan<uint> words)
        {
            if (words.Length < HeaderWords || words[0] != Magic)
            {
                throw new ArgumentException(
                    $"Not a SPIR-V module: {words.Length} words, first word 0x{(words.Length > 0 ? words[0] : 0):X8}.",
                    nameof(words));
            }

            _words = words;
            _offset = HeaderWords;
            Current = default;
        }

        public Instruction Current { get; private set; }

        public readonly InstructionEnumerator GetEnumerator() => this;

        public bool MoveNext()
        {
            if (_offset >= _words.Length)
            {
                return false;
            }

            uint header = _words[_offset];
            int wordCount = (int)(header >> 16);

            if (wordCount < 1 || _offset + wordCount > _words.Length)
            {
                return false;
            }

            Current = new Instruction(header & 0xFFFF, _words.Slice(_offset + 1, wordCount - 1));
            _offset += wordCount;

            return true;
        }
    }
}
