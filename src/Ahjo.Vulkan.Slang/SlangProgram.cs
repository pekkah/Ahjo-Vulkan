using System.Text;

using Ahjo.Vulkan.Slang.Internal;
using Ahjo.Vulkan.Slang.Native;

namespace Ahjo.Vulkan.Slang;

/// <summary>
/// A linked Slang program: the one object that can produce SPIR-V, and the
/// layout that SPIR-V was compiled against.
/// </summary>
/// <remarks>
/// <para>There is deliberately no way to construct one of these from anything
/// but a successful <c>IComponentType::link</c>. Composition changes the
/// layout: the same module reflected alone and reflected inside a composite
/// reports different descriptor sets and binding indices
/// (<c>slang.h:5378-5386</c>). Binding the type so that the SPIR-V a caller
/// fetches and the layout a caller reads come from the same linked object is
/// the cheapest place to make that impossible to get wrong.</para>
/// <para><b>A linked program is not necessarily a compilable one.</b> A program
/// whose global scope holds an interface-typed parameter links, reflects and
/// reports its entry points correctly, and refuses only at
/// <see cref="Spirv"/> — with <c>error[E50100]: no type conformances found</c>,
/// until an implementation is named through
/// <see cref="SlangCompileRequest.TypeConformances"/> or
/// <see cref="SlangProgramBuilder.AddTypeConformance"/>. <see cref="Spirv"/>
/// also refuses two shapes of invalid SPIR-V that Slang <c>v2026.22</c> emits
/// without a diagnostic, and entry points that were generated with different
/// layouts for one block — see its remarks (#255).
/// <see cref="SlangStageAttribution.PerEntryPointUsage"/> reflection does not
/// apply these checks, because it returns no code.</para>
/// <para>Dispose this before the <see cref="SlangSession"/> it came from.</para>
/// </remarks>
public sealed unsafe class SlangProgram : IDisposable
{
    private readonly SlangEntryPointInfo[] _entryPoints;
    private readonly nint[] _codeBlobs;

    // Per entry point, the failure that code generation ended in. An entry point
    // with neither a blob nor a failure has not been attempted.
    private readonly (string Message, string Diagnostics)?[] _failures;

    // Per entry point, why Spirv refuses its module for disagreeing with another
    // entry point's, or null. Computed once, on the first Spirv call that needs
    // it; the refused module stays cached.
    private string?[]? _layoutConflicts;
    private IComponentType* _linked;
    private string? _warnings;
    private SlangReflection? _programStageUnionReflection;
    private SlangReflection? _perEntryPointUsageReflection;

    internal SlangProgram(IComponentType* linked, string? warnings)
    {
        _linked = linked;
        _warnings = warnings;

        try
        {
            _entryPoints = ReadEntryPoints(linked);
            _codeBlobs = new nint[_entryPoints.Length];
            _failures = new (string Message, string Diagnostics)?[_entryPoints.Length];
            SpecializationParameterCount = (int)linked->getSpecializationParamCount();
        }
        catch
        {
            linked->release();
            _linked = null;

            throw;
        }
    }

    /// <summary>Number of entry points linked into this program.</summary>
    public int EntryPointCount => _entryPoints.Length;

    /// <summary>
    /// Number of specialization parameters the linked program still has —
    /// <c>IComponentType::getSpecializationParamCount()</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>A report, not a predicate.</b> It does <em>not</em> say whether
    /// <see cref="Spirv"/> will succeed. Measured on <c>v2026.14.1</c> /
    /// win-x64:</para>
    /// <list type="table">
    /// <item><description>a concrete program (<c>ConstantBuffer</c>s and
    /// <c>ParameterBlock</c>s) — <c>0</c></description></item>
    /// <item><description>a <c>ParameterBlock&lt;ISurface&gt;</c> with no type
    /// conformance — <c>1</c></description></item>
    /// <item><description>the same program with
    /// <c>AddTypeConformance("Glossy", "ISurface")</c> — <b><c>1</c></b>, and it
    /// generates code: a conformance does not consume a specialization
    /// parameter</description></item>
    /// <item><description>an <c>interface</c> declared but dispatched statically
    /// — <c>0</c></description></item>
    /// </list>
    /// <para>So a non-zero value means "this program has an unresolved
    /// existential or generic parameter", which is worth reporting; the third
    /// row is why nothing in this package refuses a program on the strength of
    /// it.</para>
    /// </remarks>
    public int SpecializationParameterCount { get; }

    /// <summary>
    /// Diagnostics Slang produced on calls that nonetheless succeeded —
    /// warnings, and any note the backend emitted while generating code.
    /// <see langword="null"/> when nothing was reported.
    /// </summary>
    /// <remarks>
    /// Grows when code is generated: the first <see cref="Spirv"/> call
    /// generates every entry point and appends whatever the backend said about
    /// each one that succeeded. A failure never lands here — it throws
    /// <see cref="SlangCompilationException"/>.
    /// </remarks>
    public string? Warnings => _warnings;

    /// <summary>
    /// This program's binding surface, with every
    /// <c>DescriptorBinding.Stages</c> set to the union of the program's
    /// entry-point stages.
    /// </summary>
    /// <remarks>
    /// Shorthand for
    /// <see cref="GetReflection"/><c>(SlangStageAttribution.ProgramStageUnion)</c>.
    /// Built once and cached; the reflection is a view of this program and does
    /// not outlive it.
    /// </remarks>
    public SlangReflection Reflection => GetReflection(SlangStageAttribution.ProgramStageUnion);

    internal IComponentType* LinkedComponent
        => _linked != null ? _linked : throw new ObjectDisposedException(nameof(SlangProgram));

    /// <summary>
    /// This program's binding surface as <c>DescriptorBinding</c>,
    /// <c>PushConstantRange</c> and <c>VertexAttributeDescription</c> values.
    /// </summary>
    /// <remarks>
    /// <para>The layout is read from the same linked component
    /// <see cref="Spirv"/> generates from, so the pipeline layout a caller
    /// builds and the SPIR-V a caller loads cannot disagree.</para>
    /// <para>Each mode is built once and cached. See
    /// <see cref="SlangStageAttribution"/> for what
    /// <see cref="SlangStageAttribution.PerEntryPointUsage"/> costs — it
    /// compiles every entry point and can therefore throw.</para>
    /// </remarks>
    /// <exception cref="SlangCompilationException">
    /// Slang refused to produce the program layout, or — in
    /// <see cref="SlangStageAttribution.PerEntryPointUsage"/> mode — refused to
    /// generate metadata for an entry point.
    /// </exception>
    public SlangReflection GetReflection(SlangStageAttribution attribution)
    {
        _ = LinkedComponent;

        return attribution switch
        {
            SlangStageAttribution.ProgramStageUnion
                => _programStageUnionReflection ??= new SlangReflection(this, attribution),
            SlangStageAttribution.PerEntryPointUsage
                => _perEntryPointUsageReflection ??= new SlangReflection(this, attribution),
            _ => throw new ArgumentOutOfRangeException(nameof(attribution), attribution, "Not a SlangStageAttribution value."),
        };
    }

    /// <summary>
    /// The <paramref name="index"/>-th entry point's name, stage and thread
    /// group size.
    /// </summary>
    /// <remarks>
    /// The index is the same one <see cref="Spirv"/> takes: entry point
    /// <c>i</c>'s reflection and entry point <c>i</c>'s SPIR-V describe the
    /// same function. Both follow the order the components were composed in.
    /// </remarks>
    public SlangEntryPointInfo EntryPoint(int index)
    {
        _ = LinkedComponent;
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _entryPoints.Length);

        return _entryPoints[index];
    }

    /// <summary>
    /// SPIR-V words for entry point <paramref name="entryPointIndex"/>, ready
    /// for <c>Device.CreateShaderModule(ReadOnlySpan&lt;uint&gt;)</c>.
    /// </summary>
    /// <remarks>
    /// <para>The span is a view over Slang-owned native memory this program
    /// holds a reference on — <b>valid until <see cref="Dispose"/></b>, the
    /// same contract <c>SpirvBlob.Words</c> states
    /// (<c>src/Ahjo.Vulkan/Memory/SpirvBlob.cs:37-47</c>). Copy it if it has
    /// to outlive the program.</para>
    /// <para>The first call generates code for every entry point; modules and
    /// failures are cached, so a repeated call returns the same span or throws
    /// the same exception. That first call therefore adds every entry point's
    /// warnings to <see cref="Warnings"/>, and a crash or a hang inside Slang's
    /// code generation for any one entry point (design spec E17 of #255) can be
    /// reached by a call for a different one.
    /// <see cref="SlangStageAttribution.PerEntryPointUsage"/> reflection is
    /// unchanged.</para>
    /// <para><b>A linked program is not necessarily a compilable one.</b> An
    /// interface-typed parameter with no type conformance in the linkage links,
    /// reflects and reports its entry points, and refuses only here — see the
    /// type's remarks.</para>
    /// <para><b>Three checks stand between a generated module and the
    /// caller.</b> On <c>v2026.22</c>, Slang reports success for each of these,
    /// and this refuses it (#255):</para>
    /// <list type="bullet">
    /// <item><description>an <c>OpBitcast</c> that yields an opaque type or a
    /// logical pointer — a program whose only type conformance names an
    /// implementation that holds a resource;</description></item>
    /// <item><description>an <c>OpCopyLogical</c> between types that do not
    /// logically match — a read of an interface-typed field from an element of
    /// an <c>RWStructuredBuffer</c> or
    /// <c>RasterizerOrderedStructuredBuffer</c>, or such a field in a struct
    /// nested inside a constant buffer or parameter block;</description></item>
    /// <item><description>two entry points whose modules lay out differently a
    /// block that holds an interface value, at a slot where the program declares
    /// exactly one thing. Every entry point in such a pair is refused, with
    /// empty <c>Diagnostics</c>; the others are still handed out. Not compared:
    /// blocks reached through a descriptor handle, slots two declarations share,
    /// blocks holding no interface value, programs whose layout the scope walk
    /// cannot describe, and separately linked programs.</description></item>
    /// </list>
    /// <para>They are not a SPIR-V validator.
    /// <see cref="SlangStageAttribution.PerEntryPointUsage"/> reflection does
    /// not apply them, because it returns no code.</para>
    /// </remarks>
    /// <exception cref="SlangCompilationException">
    /// The backend refused to generate code for this entry point; or the module
    /// it generated contains one of the two invalid instructions above; or this
    /// entry point and another were generated with different layouts for one
    /// block (#255). There is no path on which this returns an empty span
    /// instead.
    /// </exception>
    public ReadOnlySpan<uint> Spirv(int entryPointIndex)
    {
        _ = LinkedComponent;

        ArgumentOutOfRangeException.ThrowIfNegative(entryPointIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(entryPointIndex, _entryPoints.Length);

        GenerateAll();

        if (_failures[entryPointIndex] is (string message, string diagnostics))
        {
            throw new SlangCompilationException(message, diagnostics, innerException: null);
        }

        // Compared once, after every module that can exist does: comparing only
        // the modules asked for so far would hand out the first of a disagreeing
        // pair, and which one that is would depend on call order.
        _layoutConflicts ??= FindLayoutConflicts();

        if (_layoutConflicts[entryPointIndex] is string conflict)
        {
            throw new SlangCompilationException(conflict, string.Empty, innerException: null);
        }

        _ = TryGetModule(entryPointIndex, out ReadOnlySpan<uint> words);

        return words;
    }

    /// <summary>
    /// Generates every entry point not yet attempted, in index order. A failure
    /// is recorded per entry point and not thrown.
    /// </summary>
    internal void GenerateAll()
    {
        _ = LinkedComponent;

        for (int i = 0; i < _entryPoints.Length; i++)
        {
            if (_codeBlobs[i] == 0 && _failures[i] is null)
            {
                Generate(i);
            }
        }
    }

    /// <summary>
    /// The module generated for one entry point, whether or not
    /// <see cref="Spirv"/> hands it out.
    /// </summary>
    /// <returns>
    /// <see langword="false"/> for a recorded failure, or for an entry point not
    /// yet attempted.
    /// </returns>
    internal bool TryGetModule(int entryPointIndex, out ReadOnlySpan<uint> words)
    {
        _ = LinkedComponent;

        var blob = (ISlangBlob*)_codeBlobs[entryPointIndex];

        words = blob == null
            ? default
            : new ReadOnlySpan<uint>(blob->getBufferPointer(), (int)(blob->getBufferSize() / 4));

        return blob != null;
    }

    /// <summary>
    /// Generates one entry point and caches either its module or the
    /// <see cref="SlangCompilationException"/> it ended in. Any other exception
    /// propagates and records nothing.
    /// </summary>
    private void Generate(int entryPointIndex)
    {
        IComponentType* linked = LinkedComponent;

        try
        {
            ISlangBlob* code = null;
            ISlangBlob* diagnostics = null;
            int rc = linked->getEntryPointCode(entryPointIndex, 0, &code, &diagnostics);
            string text = SlangUtf8.TakeDiagnostics(&diagnostics);

            if (rc < 0 || code == null)
            {
                // The one failure this package can say more about than Slang
                // does: E50100 means an interface-typed parameter reached code
                // generation with no implementation in the linkage, and the fix
                // is a conformance rather than anything about this entry point.
                throw text.Contains("E50100", StringComparison.Ordinal)
                    ? new SlangCompilationException(
                        "Slang compilation failed: error[E50100]: no type conformances found. Entry point "
                        + $"{entryPointIndex} dispatches through an interface-typed parameter, so at least one "
                        + "implementation must be in the linkage. Add one with "
                        + "SlangCompileRequest.TypeConformances or "
                        + "SlangProgramBuilder.AddTypeConformance(concreteType, interfaceType). This shape links "
                        + "successfully — the failure can only appear here.",
                        text,
                        innerException: null)
                    : new SlangCompilationException(
                        $"getEntryPointCode({entryPointIndex}) (0x{rc:X8})",
                        text);
            }

            nuint size = code->getBufferSize();

            if (size == 0 || size % 4 != 0)
            {
                code->release();

                throw new SlangCompilationException(
                    $"Slang compilation failed: getEntryPointCode({entryPointIndex}) produced {size} bytes, which is not a non-empty multiple of 4.",
                    text,
                    innerException: null);
            }

            // Slang can hand back an invalid module with a successful result
            // code (#255). Checked before the blob is cached; the refusal is
            // recorded and rethrown.
            var words = new ReadOnlySpan<uint>(code->getBufferPointer(), (int)(size / 4));

            if (SlangOpaqueBitcast.TryFind(words, out uint resultId, out string produced))
            {
                code->release();

                throw new SlangCompilationException(
                    $"Slang compilation failed: getEntryPointCode({entryPointIndex}) for entry point '{_entryPoints[entryPointIndex].Name}' produced invalid SPIR-V: OpBitcast %{resultId} yields {produced}. The known cause is an interface implementation that holds a texture, sampler, buffer or acceleration structure and is the only type conformance in the program; Slang skips error[E41014] for that case. Keep resources out of the implementation, or select the type at link time (extern struct / export struct). See \"Resource-carrying implementations\" in the Ahjo.Vulkan.Slang README.",
                    text,
                    innerException: null);
            }

            if (SlangMismatchedCopy.TryFind(words, out uint copyId))
            {
                code->release();

                throw new SlangCompilationException(
                    $"Slang compilation failed: getEntryPointCode({entryPointIndex}) for entry point '{_entryPoints[entryPointIndex].Name}' produced invalid SPIR-V: OpCopyLogical %{copyId} copies between types that do not logically match. The known causes involve an interface-typed value in a buffer: reading such a field from an element of an RWStructuredBuffer or RasterizerOrderedStructuredBuffer (use a StructuredBuffer, or a read/write buffer of the interface type itself), and such a field in a struct nested inside a constant buffer or parameter block (declare the field directly in the block's element type, or read it from a StructuredBuffer). See \"Generated modules this package refuses\" in the Ahjo.Vulkan.Slang README.",
                    text,
                    innerException: null);
            }

            _warnings = JoinDiagnostics(_warnings, text);
            _codeBlobs[entryPointIndex] = (nint)code;
        }
        catch (SlangCompilationException failure)
        {
            _failures[entryPointIndex] = (failure.Message, failure.Diagnostics);
        }
    }

    /// <summary>
    /// Compares every pair of generated modules at the slots
    /// <see cref="SlangReflection.ReadInterfaceSlots"/> names, and returns for
    /// each entry point in a disagreeing pair the message it is refused with. An
    /// entry point with no module takes no part.
    /// </summary>
    private string?[] FindLayoutConflicts()
    {
        var refusals = new string?[_entryPoints.Length];
        int modules = 0;

        foreach (nint blob in _codeBlobs)
        {
            modules += blob != 0 ? 1 : 0;
        }

        // Nothing is walked unless there is a pair to compare.
        if (modules < 2)
        {
            return refusals;
        }

        HashSet<(uint Set, uint Slot)> slots;

        try
        {
            slots = SlangReflection.ReadInterfaceSlots(this);
        }
        catch (NotSupportedException)
        {
            // A program the scope walk cannot describe is not compared.
            return refusals;
        }

        if (slots.Count == 0)
        {
            return refusals;
        }

        var blocks = new Dictionary<(uint Set, uint Binding), (string Variable, Dictionary<string, (uint Offset, uint ArrayStride)> Members)>?[_entryPoints.Length];

        for (int i = 0; i < _entryPoints.Length; i++)
        {
            blocks[i] = TryGetModule(i, out ReadOnlySpan<uint> words) ? SlangBlockLayout.Read(words, slots) : null;
        }

        for (int a = 0; a < _entryPoints.Length; a++)
        {
            for (int b = a + 1; b < _entryPoints.Length; b++)
            {
                if (blocks[a] is { } first
                    && blocks[b] is { } second
                    && SlangBlockLayout.FirstDifference(first, second) is { } difference)
                {
                    string message =
                        $"Slang compilation failed: entry points '{_entryPoints[a].Name}' and '{_entryPoints[b].Name}' were generated with different layouts for one block: set {difference.Set} binding {difference.Binding} ('{difference.Variable}'), member '{difference.Path}' is at offset {difference.First.Offset} (array stride {difference.First.ArrayStride}) in one and {difference.Second.Offset} ({difference.Second.ArrayStride}) in the other. A pipeline using both would read the same buffer two ways. The known cause is an interface value in a buffer whose interface declares no [anyValueSize(N)]; declare it.";

                    // An entry point in several conflicting pairs keeps the first.
                    refusals[a] ??= message;
                    refusals[b] ??= message;
                }
            }
        }

        return refusals;
    }

    /// <summary>Releases the linked component and every cached code blob.</summary>
    public void Dispose()
    {
        IComponentType* linked = _linked;

        _linked = null;

        for (int i = 0; i < _codeBlobs.Length; i++)
        {
            var blob = (ISlangBlob*)_codeBlobs[i];

            _codeBlobs[i] = 0;

            if (blob != null)
            {
                blob->release();
            }
        }

        if (linked != null)
        {
            linked->release();
        }
    }

    /// <summary>
    /// Concatenates the non-empty diagnostics texts collected along a compile,
    /// or <see langword="null"/> when they were all empty.
    /// </summary>
    internal static string? JoinDiagnostics(params string?[] parts)
    {
        StringBuilder? builder = null;
        string? single = null;

        foreach (string? part in parts)
        {
            if (string.IsNullOrEmpty(part))
            {
                continue;
            }

            if (single is null && builder is null)
            {
                single = part;

                continue;
            }

            builder ??= new StringBuilder(single);
            single = null;

            if (builder.Length > 0 && builder[^1] != '\n')
            {
                builder.Append('\n');
            }

            builder.Append(part);
        }

        return builder is not null ? builder.ToString() : single;
    }

    private static SlangEntryPointInfo[] ReadEntryPoints(IComponentType* linked)
    {
        ISlangBlob* diagnostics = null;
        var layout = (SlangProgramLayout*)linked->getLayout(0, &diagnostics);
        string text = SlangUtf8.TakeDiagnostics(&diagnostics);

        if (layout == null)
        {
            throw new SlangCompilationException("IComponentType::getLayout", text);
        }

        ulong count = SlangApi.spReflection_getEntryPointCount(layout);
        var infos = new SlangEntryPointInfo[(int)count];

        for (ulong i = 0; i < count; i++)
        {
            infos[(int)i] = SlangEntryPoints.Read(SlangApi.spReflection_getEntryPointByIndex(layout, i));
        }

        return infos;
    }
}
