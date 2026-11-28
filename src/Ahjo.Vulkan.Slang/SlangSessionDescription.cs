using Ahjo.Vulkan.Slang.Native;

namespace Ahjo.Vulkan.Slang;

/// <summary>
/// What a <see cref="SlangSession"/> compiles for: one SPIR-V target, its
/// profile, its optimization level, the language version and default matrix
/// layout its modules compile under, and where <c>import</c> looks for files.
/// </summary>
/// <remarks>
/// <para><c>default(SlangSessionDescription)</c> is the configuration this
/// package exists to produce: SPIR-V 1.5, Slang's default optimization level,
/// Slang 2026, row-major matrices (in Slang's naming), direct SPIR-V emission
/// on, no search paths. Every member below states what "unset" means, because a
/// description struct whose zero value is invalid is a trap (issue #119's
/// valid-by-default rule).</para>
/// </remarks>
public readonly record struct SlangSessionDescription
{
    // Stored inverted so that `default` means "on". EmitSpirvDirectly is
    // Slang's own default (kDefaultTargetFlags ==
    // SLANG_TARGET_FLAG_GENERATE_SPIRV_DIRECTLY, spec E7) and it is the only
    // path this package was measured on; a bool field that defaults to false
    // would make `default(SlangSessionDescription)` mean "route SPIR-V through
    // glslang", which is both the slower path and the one that needs a native
    // library this package deliberately does not ship (spec E6 / OPEN-1).
    private readonly bool _viaGlslang;

    // Stored as the offset from SlangOptimizationLevel.Default, so the zero
    // value is the default (#280). Each default has one stored form, so record
    // equality holds between `default` and an explicit default.
    private readonly int _optimizationFromDefault;

    // Stored as the offset from SlangLanguageStandard.Slang2026, so the zero
    // value is the default (#280). One stored form, so record equality holds.
    private readonly int _languageVersionFrom2026;

    // False is row-major, so the zero value is the default (#280). UNKNOWN and
    // ROW_MAJOR share that one stored form, so record equality holds.
    private readonly bool _columnMajor;

    /// <summary>
    /// The SPIR-V profile name handed to <c>IGlobalSession::findProfile</c> —
    /// e.g. <c>Utf8Name.FromLiteral("spirv_1_5"u8)</c>. Default (null) means
    /// <c>"spirv_1_5"u8</c>.
    /// </summary>
    /// <remarks>
    /// A <see cref="Utf8Name"/> rather than a <see cref="string"/>: profile
    /// names are compile-time constants, so this is invariant #1 in its
    /// literal form — a <c>"…"u8</c> span in the assembly's read-only data
    /// segment, with no encoding step and nothing for the GC to move.
    /// <see cref="Utf8Name"/> rather than <c>ReadOnlySpan&lt;byte&gt;</c>
    /// because a <c>ref struct</c> cannot be a field of a description struct
    /// — which is the reason <see cref="Utf8Name"/> exists
    /// (<c>src/Ahjo.Vulkan/Lifecycle/Utf8Name.cs:10-12</c>).
    /// </remarks>
    public Utf8Name SpirvProfile { get; init; }

    /// <summary>
    /// Optimization level for the target. Unset, including on
    /// <c>default(SlangSessionDescription)</c>, is
    /// <see cref="SlangOptimizationLevel.Default"/>. Set
    /// <see cref="SlangOptimizationLevel.None"/> for unoptimized output.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a declared optimization level.</exception>
    public SlangOptimizationLevel Optimization
    {
        get => _optimizationFromDefault + SlangOptimizationLevel.Default;
        init => _optimizationFromDefault =
            value is >= SlangOptimizationLevel.None and <= SlangOptimizationLevel.Maximal
                ? value - SlangOptimizationLevel.Default
                : throw new ArgumentOutOfRangeException(nameof(value), value, "Not a declared optimization level.");
    }

    /// <summary>
    /// The language rules modules compile under. Unset is
    /// <see cref="SlangLanguageStandard.Slang2026"/>. Set
    /// <see cref="SlangLanguageStandard.Legacy"/> to compile existing shaders as
    /// before.
    /// </summary>
    /// <remarks>
    /// <para>A <c>#language</c> line in a module overrides the session for that
    /// module, in both directions.</para>
    /// <para>Under <see cref="SlangLanguageStandard.Slang2025"/> and later,
    /// declarations used by an importer must be <c>public</c>.</para>
    /// <para>The unset value is an explicit version number, so a Slang version
    /// bump cannot change it.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a declared language version.</exception>
    public SlangLanguageStandard LanguageVersion
    {
        get => _languageVersionFrom2026 + SlangLanguageStandard.Slang2026;
        init => _languageVersionFrom2026 =
            value is SlangLanguageStandard.Legacy or SlangLanguageStandard.Slang2025 or SlangLanguageStandard.Slang2026
                ? value - SlangLanguageStandard.Slang2026
                : throw new ArgumentOutOfRangeException(nameof(value), value, "Not a declared language version.");
    }

    /// <summary>
    /// The default layout for matrices that carry no <c>row_major</c> /
    /// <c>column_major</c> qualifier. Unset (and
    /// <see cref="SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_MODE_UNKNOWN"/>) is
    /// row-major in Slang's naming, and reads back as
    /// <see cref="SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_ROW_MAJOR"/>.
    /// </summary>
    /// <remarks>
    /// <para><b>SPIR-V names it the other way round:</b> a Slang row-major matrix
    /// is decorated <c>ColMajor</c> in the emitted module.</para>
    /// <para><b><c>slangc</c> defaults to column-major</b>, so an unqualified
    /// matrix compiled there is laid out differently from one compiled by a
    /// default session.</para>
    /// <para><see cref="SlangBufferMember.MatrixLayout"/> reports the layout each
    /// reflected matrix member ended up with.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is not a declared matrix layout.</exception>
    public SlangMatrixLayoutMode MatrixLayout
    {
        get => _columnMajor
            ? SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_COLUMN_MAJOR
            : SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_ROW_MAJOR;
        init => _columnMajor = value switch
        {
            SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_MODE_UNKNOWN
                or SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_ROW_MAJOR => false,
            SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_COLUMN_MAJOR => true,
            _ => throw new ArgumentOutOfRangeException(nameof(value), value, "Not a declared matrix layout."),
        };
    }

    /// <summary>
    /// Emit SPIR-V directly from Slang's own backend rather than routing
    /// through GLSL. <b>Defaults to <see langword="true"/></b> — this is
    /// Slang's own default and the only path
    /// <c>Ahjo.Vulkan.Slang.Native</c>'s shipped binary subset covers.
    /// Setting it <see langword="false"/> asks for a downstream compiler this
    /// package does not ship, and the compile will fail saying so.
    /// </summary>
    public bool EmitSpirvDirectly
    {
        get => !_viaGlslang;
        init => _viaGlslang = !value;
    }

    /// <summary>
    /// Directories <c>import</c> and <c>#include</c> search, in order. Null or
    /// empty (the default) means no file-system search — which is the correct
    /// setting for a program built entirely from in-memory sources.
    /// </summary>
    public string[]? SearchPaths { get; init; }

    /// <summary>
    /// Target capability atoms to add to <see cref="SpirvProfile"/> — e.g.
    /// <c>Utf8Name.FromLiteral("spvRayQueryKHR"u8)</c>. Null or empty (the
    /// default) means the profile alone.
    /// </summary>
    /// <remarks>
    /// <para><b>What this is for.</b> A profile name is a SPIR-V *version*
    /// (<c>spirv_1_5</c>); capabilities are the optional features on top of it.
    /// An entry point that uses one the profile does not declare still
    /// compiles — Slang upgrades the profile itself and warns:</para>
    /// <code>
    /// warning[E41012]: profile implicitly upgraded
    ///   entry point 'computeMain' uses additional capabilities that are not part
    ///   of the specified profile 'spirv_1_5'. The profile setting is
    ///   automatically updated to include these capabilities: 'spvRayQueryKHR'
    /// </code>
    /// <para>Declaring the capability here is how a caller says "I meant that"
    /// and gets a clean compile. It does not enable anything that was not
    /// already going to be enabled; it moves the decision from Slang's
    /// inference to the caller's description.</para>
    /// <para><b>Not part of the profile string.</b>
    /// <c>SpirvProfile = "spirv_1_5+spvRayQueryKHR"</c> does not work —
    /// <c>IGlobalSession::findProfile</c> rejects it as an unknown profile.
    /// Capabilities resolve through <c>findCapability</c> and ride as separate
    /// target options, which is why they are a separate member.</para>
    /// <para><see cref="Utf8Name"/> rather than <see cref="string"/> for the
    /// same reason as <see cref="SpirvProfile"/>: capability names are
    /// compile-time constants, so invariant #1 applies in its literal
    /// form.</para>
    /// </remarks>
    public Utf8Name[]? Capabilities { get; init; }
}
