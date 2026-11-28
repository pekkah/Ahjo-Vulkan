namespace Ahjo.Vulkan.Slang;

/// <summary>
/// The Slang language rules a session compiles a module under, unless the module
/// states its own with a <c>#language</c> line.
/// </summary>
/// <remarks>
/// <para>The values are the native <c>SlangLanguageVersion</c> numbers, which is
/// what lets <see cref="SlangCompiler.CreateSession"/> pass the level straight
/// through as a <c>CompilerOptionName.LanguageVersion</c> integer: the cast is
/// the mapping.</para>
/// <para>There is deliberately no <c>latest</c> member and no 202c member: the
/// meaning of either would move with the pinned Slang version.</para>
/// <para>The name differs from the generated
/// <c>Ahjo.Vulkan.Slang.Native.SlangLanguageVersion</c> so a file that imports
/// both namespaces does not get <c>CS0104</c>.</para>
/// </remarks>
public enum SlangLanguageStandard
{
    /// <summary>
    /// Slang's legacy rules (2018). Every declaration is public.
    /// </summary>
    Legacy = 2018,

    /// <summary>
    /// Slang 2025. Declarations are <c>internal</c> by default, so whatever an
    /// importer uses must be declared <c>public</c>.
    /// </summary>
    Slang2025 = 2025,

    /// <summary>
    /// Slang 2026. Everything 2025 changes, and in addition these are errors: a
    /// struct inheriting a struct (<c>E30811</c>), <c>(a, b)</c> as a comma
    /// expression, which is now a tuple (<c>E30019</c>), a four-component
    /// vector built from a two-component vector and a scalar (<c>E31207</c>),
    /// and <c>volatile</c> (<c>E31230</c>). <c>(Struct)0</c> warns
    /// (<c>E30087</c>).
    /// </summary>
    Slang2026 = 2026,
}
