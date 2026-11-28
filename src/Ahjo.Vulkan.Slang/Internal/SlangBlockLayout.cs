using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Ahjo.Vulkan.Slang.Internal;

/// <summary>
/// The layouts of one module's blocks at given descriptor slots, and the first
/// place two modules disagree about one.
/// </summary>
/// <remarks>
/// <para>On <c>v2026.22</c>, an interface value in a buffer whose interface
/// declares no <c>[anyValueSize(N)]</c> is sized per code generation, from the
/// types that reach it, so two entry points of one program can read one buffer
/// two ways (issue #255, design spec E11 and E19).</para>
/// <para>This is not SPIR-V validation and not a full layout description: it
/// reads the offsets and array strides of the members reachable without
/// following a pointer, which is what two modules are compared on. Block extents
/// are not read, and push-constant blocks are not read at all.</para>
/// <para>The caller says which slots to read, because valid modules differ at
/// others (spec E23). A block is identified by its set and binding, never by its
/// name.</para>
/// </remarks>
internal static class SlangBlockLayout
{
    private const int HeaderWords = 5;
    private const int MaxDepth = 32;

    private const uint OpName = 5;
    private const uint OpMemberName = 6;
    private const uint OpTypeArray = 28;
    private const uint OpTypeRuntimeArray = 29;
    private const uint OpTypeStruct = 30;
    private const uint OpTypePointer = 32;
    private const uint OpVariable = 59;
    private const uint OpDecorate = 71;
    private const uint OpMemberDecorate = 72;

    private const uint DecorationArrayStride = 6;
    private const uint DecorationBinding = 33;
    private const uint DecorationDescriptorSet = 34;
    private const uint DecorationOffset = 35;

    private const uint StorageClassUniform = 2;
    private const uint StorageClassStorageBuffer = 12;

    /// <summary>
    /// The variables of storage class <c>Uniform</c> or <c>StorageBuffer</c>
    /// whose <c>DescriptorSet</c> and <c>Binding</c> are in
    /// <paramref name="slots"/>, keyed by those, with the offset and array stride
    /// of each member path inside each. A slot at which the module declares more
    /// than one such variable is left out, whatever order they come in.
    /// </summary>
    /// <remarks>
    /// <c>Variable</c> is the variable's <c>OpName</c>, kept for a message only.
    /// A path is the member names joined by <c>.</c>, with the member's index
    /// where the module names none. An array adds <c>[]</c> to the path, and that
    /// entry carries the array's <c>ArrayStride</c>. Never throws on a truncated
    /// module: an instruction whose word count is zero or runs past the end ends
    /// the walk.
    /// </remarks>
    internal static Dictionary<(uint Set, uint Binding), (string Variable, Dictionary<string, (uint Offset, uint ArrayStride)> Members)> Read(
        ReadOnlySpan<uint> words,
        IReadOnlySet<(uint Set, uint Binding)> slots)
    {
        var blocks = new Dictionary<(uint Set, uint Binding), (string Variable, Dictionary<string, (uint Offset, uint ArrayStride)> Members)>();

        if (words.Length < HeaderWords)
        {
            return blocks;
        }

        var module = new Module();
        int offset = HeaderWords;

        while (offset < words.Length)
        {
            uint header = words[offset];
            int wordCount = (int)(header >> 16);

            if (wordCount == 0 || wordCount > words.Length - offset)
            {
                break;
            }

            module.Add(header & 0xFFFF, words.Slice(offset + 1, wordCount - 1));
            offset += wordCount;
        }

        var shared = new HashSet<(uint Set, uint Binding)>();

        foreach ((uint id, uint pointerType, uint storageClass) in module.Variables)
        {
            if (storageClass is not (StorageClassUniform or StorageClassStorageBuffer)
                || !module.Decorations.TryGetValue((id, DecorationDescriptorSet), out uint set)
                || !module.Decorations.TryGetValue((id, DecorationBinding), out uint binding)
                || !slots.Contains((set, binding))
                || !module.Pointees.TryGetValue(pointerType, out uint pointee))
            {
                continue;
            }

            if (blocks.ContainsKey((set, binding)))
            {
                shared.Add((set, binding));

                continue;
            }

            var members = new Dictionary<string, (uint Offset, uint ArrayStride)>(StringComparer.Ordinal);

            module.Walk(pointee, string.Empty, depth: 0, members);
            blocks[(set, binding)] = (module.Names.GetValueOrDefault(id, string.Empty), members);
        }

        // Dropped after every variable has been seen, so that none of them stands
        // for the slot.
        foreach ((uint Set, uint Binding) slot in shared)
        {
            blocks.Remove(slot);
        }

        return blocks;
    }

    /// <summary>
    /// The first member path that two modules' blocks both have and lay out
    /// differently, over the slots both <see cref="Read"/> results hold, visited
    /// in ascending <c>(set, binding)</c> order. <c>Variable</c> is the first
    /// module's name for the block.
    /// </summary>
    internal static (uint Set, uint Binding, string Variable, string Path, (uint Offset, uint ArrayStride) First, (uint Offset, uint ArrayStride) Second)?
        FirstDifference(
            Dictionary<(uint Set, uint Binding), (string Variable, Dictionary<string, (uint Offset, uint ArrayStride)> Members)> first,
            Dictionary<(uint Set, uint Binding), (string Variable, Dictionary<string, (uint Offset, uint ArrayStride)> Members)> second)
    {
        foreach ((uint Set, uint Binding) key in first.Keys.Order())
        {
            if (!second.TryGetValue(key, out (string Variable, Dictionary<string, (uint Offset, uint ArrayStride)> Members) other))
            {
                continue;
            }

            (string variable, Dictionary<string, (uint Offset, uint ArrayStride)> members) = first[key];

            foreach ((string path, (uint Offset, uint ArrayStride) mine) in members)
            {
                if (other.Members.TryGetValue(path, out (uint Offset, uint ArrayStride) theirs) && theirs != mine)
                {
                    return (key.Set, key.Binding, variable, path, mine, theirs);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// A SPIR-V literal string: UTF-8, little-endian within each word,
    /// null-terminated. Every shipped RID is little-endian.
    /// </summary>
    private static string ReadLiteralString(ReadOnlySpan<uint> words)
    {
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(words);
        int end = bytes.IndexOf((byte)0);

        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }

    /// <summary>The instructions of one module the walk needs.</summary>
    private sealed class Module
    {
        private readonly Dictionary<(uint Type, uint Member), string> _memberNames = [];
        private readonly Dictionary<(uint Type, uint Member), uint> _memberOffsets = [];
        private readonly Dictionary<uint, uint[]> _structs = [];
        private readonly Dictionary<uint, uint> _arrayElements = [];

        public Dictionary<uint, string> Names { get; } = [];

        public Dictionary<(uint Target, uint Decoration), uint> Decorations { get; } = [];

        public Dictionary<uint, uint> Pointees { get; } = [];

        public List<(uint Id, uint PointerType, uint StorageClass)> Variables { get; } = [];

        public void Add(uint opcode, ReadOnlySpan<uint> operands)
        {
            switch (opcode)
            {
                case OpName when operands.Length >= 2:
                    Names[operands[0]] = ReadLiteralString(operands[1..]);

                    break;

                case OpMemberName when operands.Length >= 3:
                    _memberNames[(operands[0], operands[1])] = ReadLiteralString(operands[2..]);

                    break;

                // Operands: target, decoration, value.
                case OpDecorate when operands.Length >= 3:
                    Decorations[(operands[0], operands[1])] = operands[2];

                    break;

                // Operands: struct type, member, decoration, value.
                case OpMemberDecorate when operands.Length >= 4 && operands[2] == DecorationOffset:
                    _memberOffsets[(operands[0], operands[1])] = operands[3];

                    break;

                case OpTypeStruct when operands.Length >= 1:
                    _structs[operands[0]] = operands[1..].ToArray();

                    break;

                // Operands: result id, element type, and a length for OpTypeArray.
                case OpTypeArray or OpTypeRuntimeArray when operands.Length >= 2:
                    _arrayElements[operands[0]] = operands[1];

                    break;

                // Operands: result id, storage class, pointee type.
                case OpTypePointer when operands.Length >= 3:
                    Pointees[operands[0]] = operands[2];

                    break;

                // Operands: result type, result id, storage class.
                case OpVariable when operands.Length >= 3:
                    Variables.Add((operands[1], operands[0], operands[2]));

                    break;

                default:
                    break;
            }
        }

        /// <summary>
        /// Adds every member path under <paramref name="type"/>. Pointers are not
        /// followed: neither table holds a pointer type.
        /// </summary>
        public void Walk(uint type, string path, int depth, Dictionary<string, (uint Offset, uint ArrayStride)> into)
        {
            if (depth > MaxDepth)
            {
                return;
            }

            if (_arrayElements.TryGetValue(type, out uint element))
            {
                string elements = path + "[]";

                into[elements] = (0, Decorations.GetValueOrDefault((type, DecorationArrayStride)));
                Walk(element, elements, depth + 1, into);
            }
            else if (_structs.TryGetValue(type, out uint[]? members))
            {
                for (uint m = 0; m < members.Length; m++)
                {
                    string name = _memberNames.GetValueOrDefault((type, m), m.ToString(CultureInfo.InvariantCulture));
                    string child = path.Length == 0 ? name : path + "." + name;

                    into[child] = (_memberOffsets.GetValueOrDefault((type, m)), 0);
                    Walk(members[m], child, depth + 1, into);
                }
            }
        }
    }
}
