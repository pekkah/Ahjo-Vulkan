Paired with [`../specs/2026-11-28-issue-280-slang-session-defaults-design.md`](../specs/2026-11-28-issue-280-slang-session-defaults-design.md)

# Plan: `SlangSessionDescription` defaults (#280)

Branch `issue-280-slang-optimization-default`, one PR. Verification is limited to
building what changed and running `tests/Ahjo.Vulkan.Slang.Tests`. No
full-solution test run, no `tests/Ahjo.Vulkan.Tests`, no benchmarks, no AOT
publish. Paths below are under `src/Ahjo.Vulkan.Slang/` unless they start
elsewhere.

Test command, used in steps 1 and 9:

```bash
dotnet test --project tests/Ahjo.Vulkan.Slang.Tests/Ahjo.Vulkan.Slang.Tests.csproj
```

## 1. Matrix stride: oracle test first, then the fix

### 1a. `tests/Ahjo.Vulkan.Slang.Tests/SpirvDecorations.cs`

Add constants `DecorationRowMajor = 4`, `DecorationColMajor = 5`,
`DecorationMatrixStride = 7` and:

```csharp
public static List<(string MemberName, bool RowMajorDecorated, uint MatrixStride, uint Offset)>
    ReadMatrixMembers(ReadOnlySpan<uint> words)
```

One entry per struct member that carries `MatrixStride`; names from
`OpMemberName`; throw `InvalidOperationException` if such a member lacks a name,
an `Offset`, or exactly one of `RowMajor` / `ColMajor`. Extend the class remarks'
list of opcodes/decorations accordingly.

### 1b. `tests/Ahjo.Vulkan.Slang.Tests/ShaderFixtures.cs`

Add `public const string MatrixLayouts`:

```hlsl
struct MatrixElem
{
    float2x3 m23;
    float2x4 m24;
    float3x2 m32;
    float4x4 m44;
    row_major    float2x4 rowQualified;
    column_major float2x4 colQualified;
    float tail;
};
StructuredBuffer<MatrixElem> gElems;
RWStructuredBuffer<float> gOut;
[shader("compute")]
[numthreads(1, 1, 1)]
void computeMain()
{
    MatrixElem e = gElems[0];
    gOut[0] = e.m23[1][2] + e.m24[1][3] + e.m32[2][1] + e.m44[3][3]
            + e.rowQualified[1][3] + e.colQualified[1][3] + e.tail;
}
```

Summary: non-square matrices in std430 are what separate the two stride
derivations; a std140 constant buffer reports 16 either way and cannot.

### 1c. `tests/Ahjo.Vulkan.Slang.Tests/SlangBufferLayoutTests.cs`

Add `[Fact] BufferLayout_Matrix_StrideMatchesTheEmittedSpirv` using the default
session (`Compiled.Compile`). Take the layout of
`(reflection.SetIndex(0), 0)`, assert its `Name` is `gElems`, and for each of the
six matrix members compare against `ReadMatrixMembers(program.Spirv(0))`, keyed
by name:

- `member.Offset == spirv.Offset`
- `member.MatrixStride == spirv.MatrixStride`
- `spirv.RowMajorDecorated == (member.MatrixLayout == SLANG_MATRIX_LAYOUT_COLUMN_MAJOR)`
  (the documented inversion)
- exactly six members compared.

Run the tests. Expected: this one fails on `colQualified` (reflected 16, SPIR-V
8). All others pass.

### 1d. `SlangReflection.cs` (`:1477-1495`)

Keep reading `matrixLayout` and the row-vector derivation. Branch on the layout:

```csharp
if (matrixLayout == SlangMatrixLayoutMode.SLANG_MATRIX_LAYOUT_COLUMN_MAJOR)
{
    matrixStride = sized && columns != 0 && size % columns == 0 ? size / columns : 0;
}
else if (rowLayout != null)
{
    // existing row-vector stride
}
```

Comment: the element type layout is the row vector under both layouts, so for
column-major it gives the wrong vector's stride (`float2x4`: 16 where SPIR-V
says 8); `Size / ColumnCount` is pinned against SPIR-V by the test above.

## 2. New file `SlangLanguageStandard.cs`

```csharp
public enum SlangLanguageStandard
{
    Legacy = 2018,
    Slang2025 = 2025,
    Slang2026 = 2026,
}
```

XML docs on the type and members: values are the native `SlangLanguageVersion`
numbers, so the cast is the mapping; `Legacy` makes every declaration public;
2025 makes declarations `internal` by default; 2026 adds the breaks listed in
step 8a. Remarks: there is deliberately no `latest` or 202c member (the
meaning would move with the pin), and the name differs from the generated
`SlangLanguageVersion` to avoid `CS0104`.

## 3. `SlangSessionDescription.cs`

Add `using Ahjo.Vulkan.Slang.Native;`. Next to `_viaGlslang` add
`_optimizationFromDefault` (`int`), `_languageVersionFrom2026` (`int`) and
`_columnMajor` (`bool`), each with a `//` comment saying the zero value is the
default (#280) and each default has one stored form, so record equality holds.

Replace the `Optimization` auto-property and add the two members after it:

```csharp
public SlangOptimizationLevel Optimization
{
    get => _optimizationFromDefault + SlangOptimizationLevel.Default;
    init => _optimizationFromDefault =
        value is >= SlangOptimizationLevel.None and <= SlangOptimizationLevel.Maximal
            ? value - SlangOptimizationLevel.Default
            : throw new ArgumentOutOfRangeException(nameof(value), value, "Not a declared optimization level.");
}

public SlangLanguageStandard LanguageVersion
{
    get => _languageVersionFrom2026 + SlangLanguageStandard.Slang2026;
    init => // Legacy, Slang2025, Slang2026: value - Slang2026;
            // else ArgumentOutOfRangeException(nameof(value), value, "Not a declared language version.")
}

public SlangMatrixLayoutMode MatrixLayout
{
    get => _columnMajor ? SLANG_MATRIX_LAYOUT_COLUMN_MAJOR : SLANG_MATRIX_LAYOUT_ROW_MAJOR;
    init => // switch: MODE_UNKNOWN or ROW_MAJOR => false, COLUMN_MAJOR => true,
            // else ArgumentOutOfRangeException(nameof(value), value, "Not a declared matrix layout.")
}
```

(Enum member names are shortened above; write them qualified.)

XML docs, one `<exception>` tag each:

- `Optimization`: unset, including `default`, is `Default`; set `None` for
  unoptimized output.
- `LanguageVersion`: unset is 2026; set `Legacy` to compile existing shaders as
  before; a `#language` line in a module overrides the session for that module,
  in both directions; under 2025 and later, declarations used by an importer
  must be `public`; the number is explicit so a Slang bump cannot change it.
- `MatrixLayout`: the default layout for matrices that carry no
  `row_major` / `column_major` qualifier. Unset (and `UNKNOWN`) is row-major in
  Slang's naming. **SPIR-V names it the other way round** (`ColMajor` for Slang
  row-major). **`slangc` defaults to column-major**, so an unqualified matrix
  compiled there is laid out differently. Point to
  `SlangBufferMember.MatrixLayout`.

Update the type summary and remarks (`:3-13`) to list language version and
matrix layout and their defaults.

## 4. `SlangCompiler.CreateSession`

Leave `slang_createGlobalSession(0)` (`:61`) alone.

Declare, before `SessionDesc desc = default;`, one
`CompilerOptionEntry languageVersion = default;` local with
`name = CompilerOptionName.LanguageVersion`, `value.kind = Int`,
`value.intValue0 = (int)description.LanguageVersion`.

Then, with the other `desc.*` assignments after the declaration:

- `desc.compilerOptionEntries = &languageVersion;`
  `desc.compilerOptionEntryCount = 1;`
- `desc.defaultMatrixLayoutMode = description.MatrixLayout;`

Comment: the language version must be a **session** entry; on the target it is
silently ignored (measured, `v2026.22`); Slang copies the value during
`createSession`. No other change.

## 5. Vertex-matrix refusal text

`SlangVulkanMapping.cs:55-61`, keep the exception type and condition. Message:

> Vertex input '{Name}' is a matrix ({RowCount}x{ColumnCount}). It occupies
> {SizeInLocations} consecutive vertex-input locations and this method returns a
> single VertexAttributeDescription. Declare the input as separate vector-typed
> fields, or fill one VertexAttributeDescription per location by hand: in a
> row-major session each of RowCount locations carries ColumnCount components,
> in a column-major session the reverse (issue #166, OPEN-6).

## 6. Tests

### 6a. New `tests/Ahjo.Vulkan.Slang.Tests/SlangSessionDescriptionTests.cs`

Pure value tests, no compiler. Qualify `SlangOptimizationLevel` if the native
namespace is imported.

- `[Fact] Unset_ReadsTheDefaults`: `default`, `new()` and
  `new() { Capabilities = [] }` report `Default`, `Slang2026`, `ROW_MAJOR`.
- `[Theory] Optimization_RoundTrips` over all four levels; `[Theory]
  LanguageVersion_RoundTrips` over all three; `[Theory] MatrixLayout_Reads`
  with `UNKNOWN`→`ROW_MAJOR`, `ROW_MAJOR`, `COLUMN_MAJOR`.
- `[Fact] ExplicitDefaults_EqualUnset`: all three explicit defaults (and
  `MatrixLayout = UNKNOWN`) equal `default`, same hash code; `None`, `Legacy`
  and `COLUMN_MAJOR` each compare unequal to `default`.
- Three theories taking an `int`, each casting to its enum in an object
  initializer and asserting `Assert.Throws<ArgumentOutOfRangeException>`:
  `Optimization_Undeclared_Throws` (`4`, `-1`),
  `LanguageVersion_Undeclared_Throws` (`0`, `2027`),
  `MatrixLayout_Undeclared_Throws` (`3`).

### 6b. `SlangCompilerTests.cs`

- `CreateSession_UnsetOptimization_CompilesAtDefault` (after
  `Optimization_ChangesTheEmittedSpirv`): **one** compiler, four sessions, same
  module name, `RedundantVertex` for `default`, `new()`, explicit `Default`,
  explicit `None`. First two `SequenceEqual` explicit `Default`; `default` is not
  equal to `None` (message: the fixture or `spirv-opt` no longer separates them).

Add fixtures to `ShaderFixtures.cs`: `StructInheritance` (compute entry point;
`struct Derived : Base`, writes a sum to a `RWStructuredBuffer<float>`),
`HelperWithoutPublic` (`float helper() { return 1.0; }`) and `HelperCaller`
(`import helperLib;` plus a compute entry point calling `helper()`).

- `LanguageVersion_Unset_Is2026`: `default` and explicit `Slang2026` throw
  `SlangCompilationException` whose `Diagnostics` contains `E30811`; `Slang2025`
  and `Legacy` compile with `E30816` in `Warnings`.
- `LanguageDirective_OverridesTheSession`: `"#language slang 2018\n" +
  StructInheritance` compiles in a `default` session; `"#language slang 2026\n" +
  …` fails with `E30811` in a `Legacy` session.
- `LanguageVersion_LegacyLibrary_IsImportableWithoutPublic`: in a `default`
  session, load `helperLib` from `HelperWithoutPublic` then compile
  `HelperCaller`: fails with `E30600`. In a new session, load it with
  `"#language slang 2018\n"` prefixed: compiles.
- `MatrixLayout_UnsetIsRowMajor`: one compiler; `MatrixLayouts` under `default`
  is `SequenceEqual` to explicit `ROW_MAJOR` and `UNKNOWN`, and differs from
  `COLUMN_MAJOR`.

### 6c. `SlangBufferLayoutTests.cs`

- Turn the step 1c fact into a `[Theory]` over `ROW_MAJOR` and `COLUMN_MAJOR`,
  with an overload `Compiled.Compile(moduleName, source, in
  SlangSessionDescription)`. Additionally assert literals so a symmetric
  regression shows (order `m23, m24, m32, m44, rowQualified, colQualified`):

  | session | offsets | strides |
  |---|---|---|
  | row | 0, 32, 64, 96, 160, 192 | 16, 16, 8, 16, 16, 8 |
  | column | 0, 24, 64, 96, 160, 192 | 8, 8, 16, 16, 16, 8 |

  and that unqualified members report the session's layout while the qualified
  ones report their own.
- `:311` comment: "Measured on v2026.14.1 / win-x64 with MatrixLayout unset
  (row-major)."

### 6d. `SlangReflectionTests.cs:1370`

Replace the orphaned summary with
`[Theory] Reflection_MatrixVertexInput_ThrowsNotSupported` over both layouts,
compiling `ReflectionMatrixVertexInput` inline (own `SlangCompiler`, a session
with `MatrixLayout = layout`, `session.Compile`; leave `ReflectedProgram`
unchanged). Assert two attributes; the second is `instance`, kind matrix, `Location` 1,
`SizeInLocations` 4; `MapVertexAttribute()` on it throws
`NotSupportedException` whose message contains `instance`. Copy the element out of
the span before the lambda.

## 7. Build step: `tools/msbuild/Ahjo.Vulkan.SlangShaders.targets`

- In the property group, after `SlangShaderProfile` (`:52`):
  `<SlangShaderLanguageVersion Condition="'$(SlangShaderLanguageVersion)' == ''">2026</SlangShaderLanguageVersion>`,
  comment: must match the unset value of
  `SlangSessionDescription.LanguageVersion`.
- Beside the GLSL line (`:86`):
  `<LanguageArgs Condition="'%(_AhjoSlangShader.Language)' == 'Slang'">-std $(SlangShaderLanguageVersion)</LanguageArgs>`
- Stamp (`:111-116`): add
  `<_AhjoSlangStampLine Include="slang:-std $(SlangShaderLanguageVersion)" />`.
- Header comment: a short paragraph: `.slang` items get `-std`; GLSL items do not
  (it changes their diagnostics); `.slang` items still get no matrix flag, so
  unqualified matrices are column-major here and row-major in a default
  `SlangSession`.

No `-matrix-layout-*` change.

## 8. Docs

### 8a. `README.md`

- `:13` comment: `// SPIR-V 1.5, Default optimization, Slang 2026, row-major`.
- New section `## Session defaults` before `## Diagnostics are not optional`:
  - the table of three members, unset value and opt-out;
  - `#language slang 2018|2026` per module overrides the session; two migration
    routes: mark unmigrated imported modules `#language slang 2018`, or set
    `Legacy` and mark migrated files `2026`;
  - add `public` to types before the members and functions that use them
    (`E30601`, `E30604`, errors even under legacy);
  - the spec's "What 2026 rejects" table;
  - measured on `v2026.22`: a missing `module` declaration and dispatch without
    `dyn` still compiled, unlike upstream's guide suggests;
  - a `#language` line inside an `#include`d file applies to the including
    module.
- `## Composing a program from several modules` (`:56-67`): under the default,
  whatever an importer uses must be declared `public`, in source-string modules
  too.
- Near `:518`: name `SlangSessionDescription.MatrixLayout`; `MatrixStride` is
  between rows or columns according to `MatrixLayout`.
- `:682-686`: replace the reason with step 5's (one description returned,
  `SizeInLocations` needed; both layouts measured).
- `:765-769`: add that to match a default session, `slangc` needs `-std 2026` and
  `-matrix-layout-row-major` (its own defaults differ).

### 8b. XML docs and comments

- `SlangBufferMember.cs:107-141`: `MatrixLayout` names the session property and
  qualifier override; the byte statement becomes `Size == RowCount *
  MatrixStride` for row-major and `ColumnCount * MatrixStride` for column-major.
  Rewrite the `MatrixStride` remarks: row-major from the row vector's stride,
  column-major from `Size / ColumnCount`, both pinned by
  `BufferLayout_Matrix_StrideMatchesTheEmittedSpirv`; drop "deliberately not
  derived from Size".
- `tests/Ahjo.Vulkan.Slang.Tests/ShaderFixtures.cs:84-90`: add "Re-measured on
  `v2026.22` / win-x64 with the library present: the same four counts."

### 8c. `CLAUDE.md` files and the Codex mirror

- `CLAUDE.md` (this project) `:446-448`: replace the parenthetical with "(it
  returns one description and a matrix needs `SizeInLocations` of them; the
  per-location component count follows the matrix layout, measured in both)".
- Same file, new section `## Session defaults` before `## Boundaries`, three
  bullets: every `SlangSessionDescription` member's zero value is its default and
  setters refuse undeclared values; the language version is a `SessionDesc`
  option, silently ignored on `TargetDesc`; unset matrix layout is Slang
  row-major (SPIR-V `ColMajor`), the opposite of `slangc` and of the build step.
- `tools/CLAUDE.md:13`: `.slang` items get `-std
  $(SlangShaderLanguageVersion)` (default 2026) and no matrix flag; GLSL items
  get no `-std`.
- Run `python tools/sync-codex.py`, then `python tools/sync-codex.py --check`;
  commit both sides.

`samples/` need no source change. No benchmark and no `docs/benchmarks.md` row.

## 9. Verify

1. Run the test command. The 200 existing cases and all new ones pass;
   driver-gated tests skip on a host without a driver.
2. `dotnet build samples/HeadlessTriangle/HeadlessTriangle.csproj` succeeds, and
   `ahjo-slang-shaders.stamp` under that project's `obj/` contains the line
   `slang:-std 2026`.

If an existing test fails (none did in the spec's experiment on win-x64), do not
edit expected values or pin settings on your own: stop and report. The one
exception already planned is the new stride test in step 1c before step 1d.

A build can leave `native/slang/SLANG-LICENSE.txt` marked modified with a
line-ending-only difference. Check `git diff` shows no content change, restore it
with `git checkout -- native/slang/SLANG-LICENSE.txt`, do not commit it.

## 10. PR

Commit style `Slang: …`. PR body: `Closes #280`, a note that verification was the
Slang wrapper suite plus one sample build (local platform, no sample run), and:

> **Breaking (`Ahjo.Vulkan.Slang`).** Two `SlangSessionDescription` defaults
> change, including for `default`:
>
> - `Optimization`: `None` → `Default`, as documented. SPIR-V changes and the
>   compile runs `spirv-opt` from `slang-glslang`. Opt out:
>   `Optimization = SlangOptimizationLevel.None`.
> - Language version: Slang legacy (2018) → **2026**. Opt out:
>   `LanguageVersion = SlangLanguageStandard.Legacy`.
>
> **Migrating shaders.** The usual failure is `E30600`: from 2025, declarations
> are visible to importers only when `public`. To take the release first and
> migrate later, either set `Legacy`, or add `#language slang 2018` to each
> imported module. Then migrate a module at a time: remove the line and add
> `public`, to types before their members and users. Other 2026 errors:
> `E30811` (struct inheriting a struct), `E30019` (`(a, b)` is now a tuple),
> `E31207` (vector from vector2 plus scalar), `E31230` (`volatile`). The first
> three already warn under legacy (`E30816`, `E41024`, `E31200`).
>
> On the Ahjo engine's shaders: 176 of 232 compilable files fail under 2026, all
> on visibility; marking its 34 imported modules `#language slang 2018` made all
> 232 compile.
>
> **Added.** `SlangSessionDescription.MatrixLayout`; unset is unchanged
> (row-major). Undeclared values of the three settings now throw
> `ArgumentOutOfRangeException`.
>
> **Fixed.** `SlangBufferMember.MatrixStride` was wrong for column-major
> non-square matrices.

## Open items

- **OPEN-1 (human call, spec):** reflection reports std430 offsets for
  `StructuredBuffer<T, ScalarDataLayout>` / `<T, Std140DataLayout>`. This plan
  does **not** fix it. Unless the approver widens the PR, change nothing for it;
  file a follow-up issue only if asked.
