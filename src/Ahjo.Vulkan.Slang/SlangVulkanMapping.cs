using System;
using Ahjo.Vulkan.Native;
using Ahjo.Vulkan.Slang.Native;

namespace Ahjo.Vulkan.Slang;

/// <summary>
/// Provides default mappings from Slang reflection types to Vulkan types.
/// </summary>
public static class SlangVulkanMapping
{
    /// <summary>
    /// Maps a Slang descriptor-range binding type to the Vulkan descriptor type.
    /// </summary>
    public static VkDescriptorType MapBindingType(SlangBindingType type)
    {
        bool mutable = (type & SlangBindingType.SLANG_BINDING_TYPE_MUTABLE_FLAG) != 0;

        return (type & SlangBindingType.SLANG_BINDING_TYPE_BASE_MASK) switch
        {
            SlangBindingType.SLANG_BINDING_TYPE_SAMPLER
                => VkDescriptorType.VK_DESCRIPTOR_TYPE_SAMPLER,
            SlangBindingType.SLANG_BINDING_TYPE_TEXTURE
                => mutable
                    ? VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_IMAGE
                    : VkDescriptorType.VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE,
            SlangBindingType.SLANG_BINDING_TYPE_CONSTANT_BUFFER
                => VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER,
            SlangBindingType.SLANG_BINDING_TYPE_TYPED_BUFFER
                => mutable
                    ? VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_TEXEL_BUFFER
                    : VkDescriptorType.VK_DESCRIPTOR_TYPE_UNIFORM_TEXEL_BUFFER,
            SlangBindingType.SLANG_BINDING_TYPE_RAW_BUFFER
                => VkDescriptorType.VK_DESCRIPTOR_TYPE_STORAGE_BUFFER,
            SlangBindingType.SLANG_BINDING_TYPE_COMBINED_TEXTURE_SAMPLER
                => VkDescriptorType.VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER,
            SlangBindingType.SLANG_BINDING_TYPE_INPUT_RENDER_TARGET
                => VkDescriptorType.VK_DESCRIPTOR_TYPE_INPUT_ATTACHMENT,
            SlangBindingType.SLANG_BINDING_TYPE_INLINE_UNIFORM_DATA
                => VkDescriptorType.VK_DESCRIPTOR_TYPE_INLINE_UNIFORM_BLOCK,
            SlangBindingType.SLANG_BINDING_TYPE_RAY_TRACING_ACCELERATION_STRUCTURE
                => VkDescriptorType.VK_DESCRIPTOR_TYPE_ACCELERATION_STRUCTURE_KHR,

            _ => throw new NotSupportedException($"Slang binding type {type} has no Vulkan equivalent.")
        };
    }

    /// <summary>
    /// Maps a Slang vertex attribute description to a Vulkan vertex input attribute description.
    /// </summary>
    public static VertexAttributeDescription MapVertexAttribute(this SlangVertexAttributeDescription attr, uint binding = 0, uint offset = 0)
    {
        if (attr.Kind == SlangTypeKind.SLANG_TYPE_KIND_MATRIX)
        {
            throw new NotSupportedException(
                $"Vertex input '{attr.Name}' is a matrix ({attr.RowCount}x{attr.ColumnCount}). It occupies "
                + $"{attr.SizeInLocations} consecutive vertex-input locations and this method returns a "
                + "single VertexAttributeDescription. Declare the input as separate vector-typed "
                + "fields, or fill one VertexAttributeDescription per location by hand: in a "
                + "row-major session each of RowCount locations carries ColumnCount components, "
                + "in a column-major session the reverse (issue #166, OPEN-6).");
        }

        if (attr.Kind != SlangTypeKind.SLANG_TYPE_KIND_VECTOR && attr.Kind != SlangTypeKind.SLANG_TYPE_KIND_SCALAR)
        {
            throw new NotSupportedException(
                $"Vertex input '{attr.Name}' has type kind {attr.Kind}, which has no VkFormat mapping. Vertex attributes "
                + "are scalars and vectors.");
        }

        VkFormat format = MapScalarFormat(attr.ScalarType, attr.ComponentCount);

        if (format == VkFormat.VK_FORMAT_UNDEFINED)
        {
            throw new NotSupportedException(
                $"Vertex input '{attr.Name}' is {attr.ComponentCount} x {attr.ScalarType}, which has no VkFormat mapping.");
        }

        return new VertexAttributeDescription
        {
            Location = attr.Location,
            Binding = binding,
            Format = format,
            Offset = offset
        };
    }

    /// <summary>
    /// <c>(scalar type, component count)</c> to <c>VkFormat</c>. Returns
    /// <c>VK_FORMAT_UNDEFINED</c> for a combination with no Vulkan format.
    /// </summary>
    public static VkFormat MapScalarFormat(SlangScalarType scalar, uint components) => (scalar, components) switch
    {
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT32, 1) => VkFormat.VK_FORMAT_R32_SFLOAT,
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT32, 2) => VkFormat.VK_FORMAT_R32G32_SFLOAT,
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT32, 3) => VkFormat.VK_FORMAT_R32G32B32_SFLOAT,
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT32, 4) => VkFormat.VK_FORMAT_R32G32B32A32_SFLOAT,

        (SlangScalarType.SLANG_SCALAR_TYPE_INT32, 1) => VkFormat.VK_FORMAT_R32_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT32, 2) => VkFormat.VK_FORMAT_R32G32_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT32, 3) => VkFormat.VK_FORMAT_R32G32B32_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT32, 4) => VkFormat.VK_FORMAT_R32G32B32A32_SINT,

        (SlangScalarType.SLANG_SCALAR_TYPE_UINT32, 1) => VkFormat.VK_FORMAT_R32_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT32, 2) => VkFormat.VK_FORMAT_R32G32_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT32, 3) => VkFormat.VK_FORMAT_R32G32B32_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT32, 4) => VkFormat.VK_FORMAT_R32G32B32A32_UINT,

        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT16, 1) => VkFormat.VK_FORMAT_R16_SFLOAT,
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT16, 2) => VkFormat.VK_FORMAT_R16G16_SFLOAT,
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT16, 3) => VkFormat.VK_FORMAT_R16G16B16_SFLOAT,
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT16, 4) => VkFormat.VK_FORMAT_R16G16B16A16_SFLOAT,

        (SlangScalarType.SLANG_SCALAR_TYPE_INT16, 1) => VkFormat.VK_FORMAT_R16_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT16, 2) => VkFormat.VK_FORMAT_R16G16_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT16, 3) => VkFormat.VK_FORMAT_R16G16B16_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT16, 4) => VkFormat.VK_FORMAT_R16G16B16A16_SINT,

        (SlangScalarType.SLANG_SCALAR_TYPE_UINT16, 1) => VkFormat.VK_FORMAT_R16_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT16, 2) => VkFormat.VK_FORMAT_R16G16_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT16, 3) => VkFormat.VK_FORMAT_R16G16B16_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT16, 4) => VkFormat.VK_FORMAT_R16G16B16A16_UINT,

        (SlangScalarType.SLANG_SCALAR_TYPE_INT8, 1) => VkFormat.VK_FORMAT_R8_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT8, 2) => VkFormat.VK_FORMAT_R8G8_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT8, 3) => VkFormat.VK_FORMAT_R8G8B8_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT8, 4) => VkFormat.VK_FORMAT_R8G8B8A8_SINT,

        (SlangScalarType.SLANG_SCALAR_TYPE_UINT8, 1) => VkFormat.VK_FORMAT_R8_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT8, 2) => VkFormat.VK_FORMAT_R8G8_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT8, 3) => VkFormat.VK_FORMAT_R8G8B8_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT8, 4) => VkFormat.VK_FORMAT_R8G8B8A8_UINT,

        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT64, 1) => VkFormat.VK_FORMAT_R64_SFLOAT,
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT64, 2) => VkFormat.VK_FORMAT_R64G64_SFLOAT,
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT64, 3) => VkFormat.VK_FORMAT_R64G64B64_SFLOAT,
        (SlangScalarType.SLANG_SCALAR_TYPE_FLOAT64, 4) => VkFormat.VK_FORMAT_R64G64B64A64_SFLOAT,

        (SlangScalarType.SLANG_SCALAR_TYPE_INT64, 1) => VkFormat.VK_FORMAT_R64_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT64, 2) => VkFormat.VK_FORMAT_R64G64_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT64, 3) => VkFormat.VK_FORMAT_R64G64B64_SINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_INT64, 4) => VkFormat.VK_FORMAT_R64G64B64A64_SINT,

        (SlangScalarType.SLANG_SCALAR_TYPE_UINT64, 1) => VkFormat.VK_FORMAT_R64_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT64, 2) => VkFormat.VK_FORMAT_R64G64_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT64, 3) => VkFormat.VK_FORMAT_R64G64B64_UINT,
        (SlangScalarType.SLANG_SCALAR_TYPE_UINT64, 4) => VkFormat.VK_FORMAT_R64G64B64A64_UINT,

        _ => VkFormat.VK_FORMAT_UNDEFINED,
    };

    /// <summary>
    /// Maps one reflected Slang descriptor binding to the <c>Ahjo.Vulkan</c>
    /// description type <c>Device.CreateDescriptorSetLayout</c> takes.
    /// </summary>
    /// <remarks>
    /// <para>A binding whose <see cref="SlangDescriptorBinding.Count"/> is not
    /// <see cref="SlangDescriptorCountKind.Fixed"/> has no
    /// <c>descriptorCount</c> derivable from the shader, and this overload
    /// refuses it rather than inventing one. <see cref="MapBinding(SlangDescriptorBinding, uint)"/>
    /// takes the capacity as a parameter — the mapper is where information the
    /// shader does not state gets supplied, the same reason
    /// <see cref="MapVertexAttribute"/> takes <c>binding</c> and
    /// <c>offset</c>.</para>
    /// <para>A binding whose count is <see cref="SlangDescriptorCount.IsZero">zero</see>
    /// — a zero-length resource array — is refused too, and for the opposite
    /// reason: the shader stated a count and the count is zero, so there is no
    /// <c>VkDescriptorSetLayoutBinding</c> to build. This overload returns one
    /// <c>DescriptorBinding</c> and has no value meaning "nothing", so it
    /// refuses and names the batch call.
    /// <see cref="MapBindings(ReadOnlySpan{SlangDescriptorBinding})"/> can
    /// express it, and omits the binding (issue #183).</para>
    /// </remarks>
    /// <exception cref="NotSupportedException">
    /// The binding's Slang type has no Vulkan descriptor equivalent, Slang
    /// reported no descriptor count for it, or Slang reported a descriptor
    /// count of zero.
    /// </exception>
    public static DescriptorBinding MapBinding(this SlangDescriptorBinding binding)
    {
        // Before the unmappable-type check below: a binding that produces no
        // descriptor never reaches a layout, so refusing it for an unmappable
        // Slang type would be noise about a value nobody would have emitted.
        if (binding.Count.IsZero)
        {
            throw new NotSupportedException(ZeroCountMessage(binding));
        }

        if (binding.Count.Kind != SlangDescriptorCountKind.Fixed)
        {
            throw new NotSupportedException(UnsizedBindingMessage(binding));
        }

        return new DescriptorBinding
        {
            Slot = binding.Slot,
            Type = MapBindingType(binding.Type),
            Count = binding.Count.Value,
            Stages = binding.Stages
        };
    }

    /// <summary>
    /// Maps one reflected Slang descriptor binding that reflection could not
    /// size, using the capacity the caller reserves for it.
    /// </summary>
    /// <remarks>
    /// <para>The mapper is where information the shader does not state gets
    /// supplied — the same reason <see cref="MapVertexAttribute"/> takes
    /// <c>binding</c> and <c>offset</c>. A bindless array's capacity is a
    /// property of the caller's descriptor heap, not of the shader.</para>
    /// <para><b><c>BindingFlags</c> is left at
    /// <c>DescriptorBindingFlags.None</c> on purpose.</b> Vulkan allows
    /// <c>VariableDescriptorCount</c> on at most one binding per set (the one
    /// with the highest binding number), and a set with several unbounded
    /// arrays is the motivating shape — so setting it here would produce an
    /// invalid layout. Add
    /// <c>DescriptorBindingFlags.VariableDescriptorCount</c> /
    /// <c>PartiallyBound</c> yourself, on the binding whose count actually
    /// varies.</para>
    /// </remarks>
    /// <param name="binding">The reflected binding.</param>
    /// <param name="descriptorCount">The number of descriptors to reserve.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="descriptorCount"/> is zero.</exception>
    /// <exception cref="ArgumentException">
    /// Reflection already reported a descriptor count for this binding —
    /// including a count of zero, a zero-length resource array this overload
    /// refuses to size (issue #183).
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The binding's Slang type has no Vulkan descriptor equivalent.
    /// </exception>
    public static DescriptorBinding MapBinding(this SlangDescriptorBinding binding, uint descriptorCount)
    {
        // Ahead of the zero-count branch on purpose: MapBinding(zeroBinding, 0)
        // reports the caller's 0 rather than the shader's.
        ArgumentOutOfRangeException.ThrowIfZero(descriptorCount);

        if (binding.Count.IsZero)
        {
            throw new ArgumentException(
                ZeroCountCapacityMessage(binding, descriptorCount),
                nameof(descriptorCount));
        }

        if (binding.Count.Kind == SlangDescriptorCountKind.Fixed)
        {
            throw new ArgumentException(
                $"Descriptor binding {binding.Slot} ('{binding.Name}') already has a descriptor count from "
                + $"reflection ({binding.Count.Value}). Supplying one here would override what the shader declares; "
                + "use MapBinding().",
                nameof(descriptorCount));
        }

        return new DescriptorBinding
        {
            Slot = binding.Slot,
            Type = MapBindingType(binding.Type),
            Count = descriptorCount,
            Stages = binding.Stages
        };
    }

    /// <summary>
    /// Maps one reflected Slang push-constant range to the <c>Ahjo.Vulkan</c>
    /// description type <c>Device.CreatePipelineLayout</c> takes.
    /// </summary>
    /// <remarks>
    /// <c>Size</c> is rounded up to a multiple of 4, which
    /// <c>VkPushConstantRange.size</c> and <c>vkCmdPushConstants</c> require; a
    /// reflected size need not be one. Push that many bytes, with the bytes past
    /// the declared size zeroed.
    /// </remarks>
    public static PushConstantRange MapPushConstantRange(this SlangPushConstantRange range)
    {
        return new PushConstantRange
        {
            Stages = range.Stages,
            Offset = range.Offset,
            // VkPushConstantRange.size must be a multiple of 4.
            Size = (range.Size + 3u) & ~3u
        };
    }

    /// <summary>
    /// Maps a reflected descriptor set's bindings — as returned by
    /// <c>SlangReflection.Bindings</c> — into a <c>DescriptorBinding[]</c>
    /// suitable for <c>DescriptorSetLayoutDescription.Bindings</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>One <c>DescriptorBinding</c> per
    /// <see cref="SlangDescriptorBinding.Slot"/></b>, in order of first
    /// appearance; the span need not be sorted. Entries that share a binding
    /// number must map to one <c>VkDescriptorType</c>, and no other type is
    /// substituted for two (a texture and a sampler do not become a combined
    /// image sampler). The result has the largest of their counts and every
    /// stage of theirs. Its <c>Count</c> is what a descriptor pool is sized
    /// from. <c>BindingFlags</c> is left at
    /// <c>DescriptorBindingFlags.None</c>; a caller that adds
    /// <c>VariableDescriptorCount</c> must not allocate fewer descriptors than a
    /// fixed array sharing the binding declares.
    /// <see cref="MapBinding(SlangDescriptorBinding)"/> and layouts built by hand
    /// are not checked (#255).</para>
    /// <para>This overload refuses a binding number that has an entry with no
    /// count, as <see cref="MapBinding(SlangDescriptorBinding)"/> does.</para>
    /// <para><b>A binding whose count is zero is omitted</b> — a zero-length
    /// resource array (<c>Texture2D gTex[0]</c>). Slang reserves the binding
    /// number for it and emits no SPIR-V variable, and no shader code can index
    /// it, so the layout that matches the emitted module is the one without it:
    /// a hole at the reserved number, which Vulkan permits
    /// (<c>VUID-VkDescriptorSetLayoutCreateInfo-binding-00279</c> requires
    /// binding numbers to be <em>distinct</em>, not contiguous). Issue #183.</para>
    /// <para><b>The result is therefore not positionally aligned with the
    /// <c>reflection.Bindings(i)</c> span it came from</b> — it can be shorter,
    /// for this reason or because entries share a binding number. Correlate the
    /// two on <see cref="SlangDescriptorBinding.Slot"/>, never on index.</para>
    /// <para><b>The result may be empty</b> — when every binding of the set is
    /// zero-count, nothing is kept. That is the correct layout for a set whose
    /// every binding is a zero-length resource array: the emitted SPIR-V
    /// decorates nothing, so the matching descriptor set layout has no bindings.
    /// <c>Device.CreateDescriptorSetLayout</c> accepts an empty
    /// <c>Bindings</c> span and produces exactly that layout (issue #191).</para>
    /// </remarks>
    /// <exception cref="NotSupportedException">
    /// A binding's Slang type has no Vulkan descriptor equivalent; two entries
    /// at one binding number map to different descriptor types; or Slang
    /// reported no descriptor count for one of them — see
    /// <see cref="MapBindings(ReadOnlySpan{SlangDescriptorBinding}, SlangUnboundedCapacity)"/>.
    /// </exception>
    public static DescriptorBinding[] MapBindings(this ReadOnlySpan<SlangDescriptorBinding> bindings)
    {
        return MapSlots(bindings, capacity: null);
    }

    /// <summary>
    /// Maps a reflected descriptor set's bindings, asking
    /// <paramref name="capacity"/> for the descriptor count of each binding
    /// reflection could not size.
    /// </summary>
    /// <remarks>
    /// <para><b>One <c>DescriptorBinding</c> per
    /// <see cref="SlangDescriptorBinding.Slot"/></b>, in order of first
    /// appearance; the span need not be sorted. Entries that share a binding
    /// number must map to one <c>VkDescriptorType</c>, and no other type is
    /// substituted for two (a texture and a sampler do not become a combined
    /// image sampler). All of that is checked before
    /// <paramref name="capacity"/> is asked about anything. The result has every
    /// stage of the entries and the largest of their counts: for a binding
    /// number with an unsized entry, <paramref name="capacity"/> is asked once,
    /// about the first such entry in the span, and the count is the larger of its
    /// answer and the largest fixed count. The returned <c>Count</c> can
    /// therefore exceed the answer, and is what a descriptor pool is sized from.
    /// A caller that adds <c>VariableDescriptorCount</c> must not allocate fewer
    /// descriptors than a fixed array sharing the binding declares.
    /// <see cref="MapBinding(SlangDescriptorBinding, uint)"/> and layouts built
    /// by hand are not checked (#255).</para>
    /// <para><paramref name="capacity"/> is <b>not</b> called for a binding
    /// whose <see cref="SlangDescriptorBinding.Count"/> is
    /// <see cref="SlangDescriptorCountKind.Fixed"/>, so an implementation may
    /// assume it is only ever asked about bindings it must size. A resolver
    /// rather than one <see cref="uint"/> because a set may hold several
    /// unbounded arrays whose capacities a heap picks independently.</para>
    /// <para>The mapper is where information the shader does not state gets
    /// supplied — the same reason <see cref="MapVertexAttribute"/> takes
    /// <c>binding</c> and <c>offset</c>. See
    /// <see cref="MapBinding(SlangDescriptorBinding, uint)"/> for why the
    /// bindless <c>DescriptorBindingFlags</c> are still the caller's to set.</para>
    /// <para><b>A binding whose count is zero is omitted</b> — a zero-length
    /// resource array (<c>Texture2D gTex[0]</c>). Slang reserves the binding
    /// number for it and emits no SPIR-V variable, and no shader code can index
    /// it, so the layout that matches the emitted module is the one without it.
    /// <paramref name="capacity"/> is not asked about such a binding; it never
    /// was, since a zero count is <see cref="SlangDescriptorCountKind.Fixed"/>.
    /// Issue #183.</para>
    /// <para><b>The result is therefore not positionally aligned with the
    /// <c>reflection.Bindings(i)</c> span it came from</b> — it can be shorter,
    /// for this reason or because entries share a binding number. Correlate the
    /// two on <see cref="SlangDescriptorBinding.Slot"/>, never on index.</para>
    /// <para><b>The result may be empty</b> — when every binding of the set is
    /// zero-count, nothing is kept and <paramref name="capacity"/> is never
    /// asked. That is the correct layout for a set whose every binding is a
    /// zero-length resource array: the emitted SPIR-V decorates nothing, so the
    /// matching descriptor set layout has no bindings.
    /// <c>Device.CreateDescriptorSetLayout</c> accepts an empty
    /// <c>Bindings</c> span and produces exactly that layout (issue #191).</para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="capacity"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="capacity"/> returned zero.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// A binding's Slang type has no Vulkan descriptor equivalent, or two
    /// entries at one binding number map to different descriptor types.
    /// </exception>
    public static DescriptorBinding[] MapBindings(
        this ReadOnlySpan<SlangDescriptorBinding> bindings,
        SlangUnboundedCapacity capacity)
    {
        ArgumentNullException.ThrowIfNull(capacity);

        return MapSlots(bindings, capacity);
    }

    /// <summary>
    /// Maps a program's reflected push-constant ranges — as returned by
    /// <c>SlangReflection.PushConstantRanges</c> — into a
    /// <c>PushConstantRange[]</c> suitable for
    /// <c>PipelineLayoutDescription.PushConstantRanges</c>.
    /// </summary>
    public static PushConstantRange[] MapPushConstantRanges(this ReadOnlySpan<SlangPushConstantRange> ranges)
    {
        var result = new PushConstantRange[ranges.Length];
        for (int i = 0; i < ranges.Length; i++)
            result[i] = ranges[i].MapPushConstantRange();
        return result;
    }

    /// <summary>
    /// The refusal <see cref="MapBinding(SlangDescriptorBinding)"/> raises for a
    /// binding reflection could not size. Both kinds name the fix; only the
    /// first sentence differs.
    /// </summary>
    private static string UnsizedBindingMessage(SlangDescriptorBinding binding)
    {
        string cause = binding.Count.Kind == SlangDescriptorCountKind.Unbounded
            ? $"Descriptor binding {binding.Slot} ('{binding.Name}') is an unbounded (bindless) array: Slang reports "
              + "no descriptor count for it. Reflection cannot choose your heap's capacity."
            : $"Descriptor binding {binding.Slot} ('{binding.Name}') reports a descriptor count that depends on "
              + "unresolved generic parameters or link-time constants. Reflect a fully specialized program, or call "
              + "MapBinding(binding, descriptorCount).";

        return cause
            + " Call MapBinding(binding, descriptorCount) with the capacity you reserve, and set "
            + "DescriptorBindingFlags.VariableDescriptorCount yourself on the one binding of the set whose count "
            + "actually varies — Vulkan allows it on at most one binding per set.";
    }

    /// <summary>
    /// The refusal <see cref="MapBinding(SlangDescriptorBinding)"/> raises for a
    /// binding that declares zero descriptors.
    /// </summary>
    private static string ZeroCountMessage(SlangDescriptorBinding binding)
    {
        return $"Descriptor binding {binding.Slot} ('{binding.Name}') declares zero descriptors: it is a zero-length "
            + "resource array (Texture2D gTex[0], or gTex[N] with N = 0). Slang reserves the binding number for it "
            + "and emits no SPIR-V variable, and no shader code can index it, so there is no "
            + "VkDescriptorSetLayoutBinding to build — mapping it would put a descriptor in the layout that the "
            + "shader never declared. MapBindings(span) omits such bindings from the layout it returns; skip this "
            + "one, or test for it yourself with SlangDescriptorCount.IsZero.";
    }

    /// <summary>
    /// The refusal <see cref="MapBinding(SlangDescriptorBinding, uint)"/> raises
    /// for a binding that declares zero descriptors. Separate from the generic
    /// "already has a count" text because that one reads as though reflection's
    /// <c>0</c> were the caller's mistake.
    /// </summary>
    private static string ZeroCountCapacityMessage(SlangDescriptorBinding binding, uint descriptorCount)
    {
        return $"Descriptor binding {binding.Slot} ('{binding.Name}') declares zero descriptors — a zero-length "
            + $"resource array — so there is nothing for this overload to size. Reserving {descriptorCount} "
            + "descriptors here would put descriptors in the layout that no shader code can index: a zero-length "
            + "array cannot be indexed statically (error[E30029]) or dynamically (error[E99997]). "
            + "MapBindings(span) omits such bindings from the layout it returns.";
    }

    /// <summary>
    /// One <c>DescriptorBinding</c> per binding number that has a non-zero-count
    /// entry, in order of first appearance. Entries sharing a number must map to
    /// one descriptor type; the result has the largest count and every stage.
    /// </summary>
    /// <param name="bindings">The bindings of one set.</param>
    /// <param name="capacity">
    /// Sizes a binding number that has an unsized entry, or
    /// <see langword="null"/> to refuse it.
    /// </param>
    private static DescriptorBinding[] MapSlots(
        ReadOnlySpan<SlangDescriptorBinding> bindings,
        SlangUnboundedCapacity? capacity)
    {
        // Every type conflict is found before capacity is asked about anything: a
        // refused set must not leave the caller having reserved descriptors.
        int slots = 0;

        for (int i = 0; i < bindings.Length; i++)
        {
            if (bindings[i].Count.IsZero)
            {
                continue;
            }

            int first = FirstAt(bindings, bindings[i].Slot);

            if (first == i)
            {
                slots++;
            }
            else if (MapBindingType(bindings[first].Type) != MapBindingType(bindings[i].Type))
            {
                throw new NotSupportedException(TwoTypesMessage(bindings[first], bindings[i]));
            }
        }

        var result = new DescriptorBinding[slots];
        int n = 0;

        for (int i = 0; i < bindings.Length; i++)
        {
            if (bindings[i].Count.IsZero || FirstAt(bindings, bindings[i].Slot) != i)
            {
                continue;
            }

            ShaderStages stages = ShaderStages.None;
            uint count = 0;
            SlangDescriptorBinding? unsized = null;

            for (int j = i; j < bindings.Length; j++)
            {
                if (bindings[j].Count.IsZero || bindings[j].Slot != bindings[i].Slot)
                {
                    continue;
                }

                stages |= bindings[j].Stages;

                if (bindings[j].Count.TryGetValue(out uint fixedCount))
                {
                    count = Math.Max(count, fixedCount);
                }
                else
                {
                    unsized ??= bindings[j];
                }
            }

            if (unsized is { } open)
            {
                DescriptorBinding sized = capacity is null ? open.MapBinding() : open.MapBinding(capacity(open));

                count = Math.Max(count, sized.Count);
            }

            result[n++] = new DescriptorBinding
            {
                Slot = bindings[i].Slot,
                Type = MapBindingType(bindings[i].Type),
                Count = count,
                Stages = stages,
            };
        }

        return result;
    }

    /// <summary>The first non-zero-count entry at <paramref name="slot"/>.</summary>
    private static int FirstAt(ReadOnlySpan<SlangDescriptorBinding> bindings, uint slot)
    {
        for (int i = 0; i < bindings.Length; i++)
        {
            if (!bindings[i].Count.IsZero && bindings[i].Slot == slot)
            {
                return i;
            }
        }

        return -1;
    }

    private static string TwoTypesMessage(SlangDescriptorBinding first, SlangDescriptorBinding other)
        => $"Descriptor binding {first.Slot} is declared with two descriptor types: '{first.Name}' ({MapBindingType(first.Type)}) and '{other.Name}' ({MapBindingType(other.Type)}). A descriptor set layout binding has one descriptor type. Give the declarations different [[vk::binding]]s, or build this set layout yourself.";
}
