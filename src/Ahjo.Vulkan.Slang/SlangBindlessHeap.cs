namespace Ahjo.Vulkan.Slang;

/// <summary>
/// Slang's bindless resource heap as a program's SPIR-V declares it: the one
/// descriptor set <c>DescriptorHandle</c> values index into.
/// </summary>
/// <remarks>
/// <para>Obtained from <see cref="SlangReflection.TryGetBindlessHeap"/>. It is
/// separate from <see cref="SlangDescriptorBinding"/> on purpose: one heap
/// binding can hold several descriptor types, so it does not map the way an
/// ordinary binding does. Map it with
/// <c>SlangVulkanMapping.MapBindings(heap, capacity)</c>.</para>
/// <para>It reports what the generated modules declare, so a descriptor type no
/// entry point reads is absent.</para>
/// </remarks>
public sealed class SlangBindlessHeap
{
    private readonly SlangBindlessBinding[] _bindings;

    internal SlangBindlessHeap(uint set, SlangBindlessBinding[] bindings)
    {
        Set = set;
        _bindings = bindings;
    }

    /// <summary>
    /// The Vulkan set number of the heap — Slang's bindless space index, a set
    /// the program does not otherwise declare.
    /// </summary>
    public uint Set { get; }

    /// <summary>
    /// One entry per distinct <c>(Slot, Type)</c>, ordered by <c>Slot</c> and
    /// then <c>Type</c>. A slot appears more than once exactly when handles of
    /// several descriptor types share it.
    /// </summary>
    public ReadOnlySpan<SlangBindlessBinding> Bindings => _bindings;
}
