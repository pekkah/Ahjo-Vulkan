using Ahjo.Vulkan.Slang.Native;

namespace Ahjo.Vulkan.Slang;

/// <summary>
/// One descriptor type at one binding of a <see cref="SlangBindlessHeap"/>.
/// </summary>
public readonly record struct SlangBindlessBinding
{
    /// <summary>The Vulkan binding number within the heap's set.</summary>
    public uint Slot { get; init; }

    /// <summary>
    /// The Slang binding type of the descriptors the modules declare there. Map
    /// it with <c>SlangVulkanMapping.MapBindingType</c>. Read-only and
    /// read-write storage buffers both report
    /// <c>SLANG_BINDING_TYPE_RAW_BUFFER</c>: Vulkan has one descriptor type for
    /// them.
    /// </summary>
    public SlangBindingType Type { get; init; }

    /// <summary>The stages of the entry points whose module declares it.</summary>
    public ShaderStages Stages { get; init; }
}
