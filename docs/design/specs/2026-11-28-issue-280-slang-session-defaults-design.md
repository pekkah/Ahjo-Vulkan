# `SlangSessionDescription` defaults: optimization, language version, matrix layout

**Issue:** [#280](https://github.com/pekkah/Ahjo-Vulkan/issues/280): *SlangSessionDescription.Optimization defaults to None, not Default as documented*
**Plan:** [`../plans/2026-11-28-issue-280-slang-session-defaults.md`](../plans/2026-11-28-issue-280-slang-session-defaults.md)
**Date:** 2026-11-28

The issue asks for the optimization fix only. The user widened it to a language
version and a matrix layout setting. The three decisions below share one type and
one pull request, but each can be rejected on its own.

| Setting | Unset today | Unset after | Breaking |
|---|---|---|---|
| `Optimization` | `None` | `Default` | yes |
| `LanguageVersion` (new) | Slang legacy (2018) | 2026 | yes |
| `MatrixLayout` (new) | Slang row-major | Slang row-major | no |

## Problem

- **Optimization.** `Optimization` is a plain auto-property
  (`src/Ahjo.Vulkan.Slang/SlangSessionDescription.cs:46`), so unset is `0` =
  `None` (`SlangOptimizationLevel.cs:17,20`), cast straight into the target
  option (`SlangCompiler.cs:120-122`). The type remarks
  (`SlangSessionDescription.cs:8-13`), the property summary (`:42-45`) and the
  `Default` member (`SlangOptimizationLevel.cs:19`) all promise `Default`.
- **Language version.** `CreateSession` sets no language version
  (`SlangCompiler.cs:107-169`), so every session compiles Slang's legacy rules
  (`SLANG_LANGUAGE_VERSION_DEFAULT = LEGACY`, `native/slang/include/slang.h:5983`).
  A caller cannot choose another. The build step passes no `-std`
  (`tools/msbuild/Ahjo.Vulkan.SlangShaders.targets:146`).
- **Matrix layout.** `CreateSession` leaves
  `SessionDesc.defaultMatrixLayoutMode` zeroed (`SlangCompiler.cs:164-169`),
  although the C++ default is row-major (`slang.h:4568`). A caller cannot choose
  the other layout.

## Evidence

All measurements: win-x64, pinned Slang `v2026.22`, through a scratch copy of
the wrapper with the decisions applied (rebuilt DLL swapped into a copy of the
test output) unless a line says `slangc`. Upstream source citations are at tag
`v2026.22`.

### The suite and the repo's shaders

- The unmodified Slang suite passes 200/200. With each stage of the change
  applied (optimization only; plus language version; plus matrix layout, stride
  fix and setter guards) it passed 200/200 in every run, none skipped.
- No existing test needs pinning to an old setting and no golden value moves.

### Consumers

- `SlangCompiler.CreateSession` (LSP `findReferences`): 58 call sites; 55 leave
  `Optimization` unset (50 in `tests/Ahjo.Vulkan.Slang.Tests`, 45 of them
  `CreateSession(default)`; `samples/AotSmoke/Program.cs:40`;
  `HelloDlaa/CubePipeline.cs:50`; `HelloFrameGen/CubePipeline.cs:59` and
  `OverlayPipelines.cs:48`; `HelloRayQuery/RayQueryPipeline.cs:51`). All 58 are
  affected by the language default.
- `SlangBufferMember.MatrixStride` (LSP): one writer (`SlangReflection.cs:1536`),
  two test reads (`SlangBufferLayoutTests.cs:322,328`). `MatrixLayout`: one
  writer (`:1535`), one test read (`:315`).
- `SlangVulkanMapping.MapVertexAttribute` (LSP): no C# caller, only three doc
  `cref`s.

### Optimization

- `ShaderFixtures.RedundantVertex` emits 317 words at `None`, 313 at `Default`,
  245 at `High` and `Maximal`, matching the comment at
  `ShaderFixtures.cs:84-90`.
- On the 33 standalone fixtures, `SpirvDecorations` readings (bindings with
  names, input locations, member offsets, entry names) are identical at `None`
  and `Default`. Per-entry-point stage attribution is identical on those and the
  11 sample shaders.
- Slang compiles the undeclared levels `4`, `7` and `-1` without a diagnostic,
  to the same word count as `Default`.
- The issue's proposed property initializer does not compile without a declared
  constructor (`CS8983`), and with one `default(SlangSessionDescription)` still
  bypasses it. #119's rule covers only `new()`
  ([spec](2026-06-12-issue-119-valid-by-default-descriptions-design.md), `:51-52`);
  this type promises `default` too (`SlangSessionDescription.cs:8-13,16-23`).

### Language version

- **Placement.** `CompilerOptionName.LanguageVersion` takes effect on
  `SessionDesc.compilerOptionEntries`. On `TargetDesc` entries it is silently
  ignored. Upstream reads the linkage option set
  (`slang-compile-request.cpp:518,552`) and copies the entry values during
  `createSession` (`CompilerOptionSet::load`).
- **Global session.** `slang_createGlobalSession(0)` (`SlangCompiler.cs:61`)
  serves Legacy, 2025 and 2026 sessions, alternating. The header's
  `minLanguageVersion = 2025` (`slang.h:6004`) is not read by
  `slang_createGlobalSessionImpl`.
- **Load paths.** The setting applies to `LoadModuleFromSource`, `LoadModule`
  through search paths, and implicit `import`s.
- **`#language` wins**, in both directions, per module. A 2018 module imports
  and is imported freely (all its declarations are public). A 2026 module hides
  non-`public` declarations from every importer, whatever the importer's version.
  An `__include`d file follows its module. A directive inside a textually
  `#include`d file sets the including module's version. Conflicting directives
  fail (`E00126`).
- **Undeclared values.** `0`, `1`, `1999`, `2019`, `2028`, `9999`, `-1` fail
  with `E15207`. `2027` (202c) is accepted silently; the header says its numeric
  value may change (`slang.h:5977-5979`).
- **What 2026 rejects**, with the legacy warning that flags it early:

  | Construct | Legacy | 2025 | 2026 |
  |---|---|---|---|
  | non-`public` declaration used across modules | ok | `E30600` | `E30600` |
  | struct inherits struct | warns `E30816` | warns | `E30811` |
  | `(a, b)` as a comma expression | warns `E41024` | warns | `E30019` |
  | 4-component vector from `(vector2, scalar)` | warns `E31200` | warns | `E31207` |
  | `volatile` | ok | warns `E31231` | `E31230` |
  | `(Struct)0` | ok | ok | warns `E30087` |

- Upstream's guide (`docs/user-guide/11-language-version.md`) also says a
  `module` declaration is required from 2025 and dynamic dispatch needs `dyn`
  in 2026. Neither was enforced: a source without `module`, an interface local
  reassigned at run time, and the interface-typed `ParameterBlock` fixture all
  compiled.
- Adding `public` has an order: a `public` member of a non-public struct
  (`E30601`) and a `public` function with a non-public parameter type (`E30604`)
  are errors even under legacy.
- **Repo shaders need no change.** Across 52 comparisons (fixtures, composed and
  conformance-linked programs including a resource-carrying one, 13 `.slang`
  files) Legacy and 2026 give identical SPIR-V, reflection, oracle readings and
  warnings. The README's code blocks contain no version-sensitive shader source.
- **Build step (`slangc`).** All current items (`.slang` and GLSL) compile with
  `-std 2026` under `-warnings-as-errors all` to byte-identical SPIR-V. `-std`
  is not ignored for GLSL: under 2026 a GLSL comma expression keeps its meaning
  but loses warning `E41024`. An unknown value fails with `E15207`. The targets
  file is repo-internal: imported by `Directory.Build.targets:3`, referenced by
  no pack item.

### Matrix layout

- Zeroed and explicit row-major give identical SPIR-V, reflection and warnings
  on the 52 repo comparisons and 232 shaders of the Ahjo engine. The harness
  detects a change: column-major altered 12 of the 52 and 1 of the 232. Upstream
  resolves "unknown" to row-major (`CompilerOptionSet::getMatrixLayoutMode`).
- Naming is inverted against SPIR-V: a Slang row-major member is decorated
  `ColMajor`, column-major `RowMajor`. `slangc` with no flag is column-major, the
  opposite of the wrapper's unset behavior. All matrices in the repo's `.slang`
  files carry an explicit `row_major`.
- A per-declaration `row_major` / `column_major` qualifier overrides the session.
- Undeclared values `3` and `7` compile silently as row-major.
- **Reflected `MatrixStride` is wrong for column-major members, today.** On the
  unmodified wrapper, `column_major float2x3` and `float2x4` in a
  `StructuredBuffer` report 16 while SPIR-V decorates 8. The walk always reads
  the stride of the row vector (`SlangReflection.cs:1481-1494`). A column-major
  session would apply this to every non-square matrix.
- `Size / ColumnCount` equals the SPIR-V `MatrixStride` for column-major members
  in std430 (8 shapes) and in a std140 constant buffer (the 4 shapes probed).
  With that derivation, reflected offsets and strides equal SPIR-V for
  `float2x3`, `float2x4`, `float3x2`, `float4x4` and qualified members under both
  session layouts. Row-major strides were already correct.
- **Vertex inputs, both layouts.** Row-major: `RowCount` locations of
  `ColumnCount` components. Column-major: the reverse. `SizeInLocations` agrees
  with SPIR-V in both. So the refusal's stated reason, "only column-major has
  been verified" (`SlangVulkanMapping.cs:53-62`, `README.md:682-686`,
  `src/Ahjo.Vulkan.Slang/CLAUDE.md:446-448`), is wrong: the earlier probe ran the
  default session, which is Slang row-major
  ([#166 spec](2026-08-01-issue-166-slang-support-design.md), E16).
- The refusal is untested: `SlangReflectionTests.cs:1370` is a doc comment with
  no method, and `ShaderFixtures.ReflectionMatrixVertexInput` is unused.
- **Separate defect found while probing.** For
  `StructuredBuffer<T, ScalarDataLayout>` and `<T, Std140DataLayout>`,
  `TryGetBufferLayout` reports the std430 offsets while SPIR-V uses natural or
  std140 offsets (a `row_major float2x3`: reflected at 64, emitted at 56 under
  scalar layout). See OPEN-1.

Not measured: linux-x64, compile time, GPU run time, running any sample.

## Decision

### Common rule

Each of the three members has a zero value that **is** its default, so
`default(SlangSessionDescription)`, `new()` and an explicit default compare
equal. Each setter accepts only declared values and throws
`ArgumentOutOfRangeException` otherwise, because Slang substitutes silently for
undeclared optimization levels and matrix layouts and accepts `2027`. This is
the technique `_viaGlslang` already uses.

### D1. Unset `Optimization` is `Default`

Stored as an offset from `SlangOptimizationLevel.Default`. `None` stays
expressible; the enum keeps the native numbering; the cast in `CreateSession`
stays the mapping. `Default`, not `High` or `Maximal`: it is what the three
existing doc statements promise, and nothing measured argues for a higher level
(Ahjo reported `Default` and `High` both slower than `None` on one kernel).

Why not the alternatives:

- **Property initializer plus constructor** (the issue's proposal): leaves
  `default` at `None`.
- **Nullable backing field:** `default` and explicit `Default` compare unequal
  unless `init` also normalizes to `null`, a second rule for the same result.
- **Normalize `0` in `CreateSession`:** `None` becomes unrequestable.
- **Renumber the enum:** breaks the match with the native constants.
- **Docs-only:** makes an accidental `None` the contract.

### D2. `LanguageVersion` defaults to 2026

New wrapper enum `SlangLanguageStandard { Legacy = 2018, Slang2025 = 2025,
Slang2026 = 2026 }`, property `LanguageVersion`, stored as an offset from 2026,
passed on `SessionDesc.compilerOptionEntries`. The build step passes `-std 2026`
to `.slang` items through a `SlangShaderLanguageVersion` property that is part of
the up-to-date stamp. GLSL items get no `-std`.

The default is the explicit number, so a Slang pin bump cannot change language
rules. 202c and `latest` are not members. A shader can still opt in with its own
line: `#language slang 202c` and `next` were accepted in a default session, and
the wrapper does not inspect directives.

Why not the alternatives:

- **Stay on legacy, opt in to 2026:** rejected by the user; the break is
  deliberate so that downstream upgrades now.
- **`latest`:** the meaning moves with the pin.
- **Expose 202c:** upstream says it breaks and its number may change.
- **Name the enum `SlangLanguageVersion`:** collides with the generated
  `Ahjo.Vulkan.Slang.Native.SlangLanguageVersion` (`CS0104` in a probe).
- **Reuse the native enum:** it publishes `LATEST` and `NEXT`.
- **Apply `-std` to GLSL items too:** a Slang language rule would change GLSL
  diagnostics.

### D3. `MatrixLayout` is settable; unset stays row-major

Property `MatrixLayout` of the native `SlangMatrixLayoutMode`, the type
`SlangBufferMember.MatrixLayout` already reports. `UNKNOWN` (zero) reads back as
`ROW_MAJOR`; the value is always passed explicitly. The member documentation
states the SPIR-V inversion and the difference from `slangc`.

The stride correction has no known downstream reader: a search of the Ahjo C#
sources found no use of `SlangBufferMember.MatrixStride`, `MatrixLayout` or
`MapVertexAttribute` (the only `MatrixStride` hits are an unrelated constant of
that engine's own).

The cost of the native type: setting it needs the native namespace, and a file
that imports both namespaces must qualify `SlangOptimizationLevel`, an existing
collision. One type for "what I asked for" and "what reflection reports" is
worth that.

Reflection's stride derivation is corrected in the same change: column-major
uses `Size / ColumnCount`, row-major is unchanged. This reverses the remark that
the stride is deliberately not derived from `Size`
(`SlangBufferMember.cs:131-140`); the new rule is pinned against SPIR-V. Shipping
the setting without it would ship wrong strides.

`MapVertexAttribute` keeps refusing matrices for the real reason: it returns one
description and a matrix needs `SizeInLocations` of them.

The build step is **not** changed. Its `.slang` items keep `slangc`'s
column-major default; no repo shader depends on it, and changing it would
transpose any future unqualified matrix relative to today. The difference is
documented.

Why not the alternatives:

- **Pin and document only:** the user asked for a setting.
- **Make `slangc`'s column-major the unset value:** silently transposes every
  unqualified matrix of existing callers.
- **A new wrapper enum:** two types for one concept, with a mapping.
- **Lift the vertex refusal:** needs a multi-result API; not requested.
- **Leave the stride bug for later:** the new setting would make it routine.

## Consequences

One pull request, one release note (text in the plan).

- Emitted SPIR-V changes for every caller that leaves `Optimization` unset, and
  those compiles now need the shipped `slang-glslang` (`spirv-opt`).
- Opt-outs: `Optimization = SlangOptimizationLevel.None`,
  `LanguageVersion = SlangLanguageStandard.Legacy`.
- `MatrixStride` changes for column-major non-square members (bug fix).

### Downstream sizing (Ahjo engine, read-only)

235 tracked `.slang` files copied to a scratch directory and compiled with the
engine's own profile and search root.

- 232 compile standalone under legacy. The other 3: two intentionally rejected
  fixtures and one that needs a type conformance.
- Under a 2026 (or 2025) default, **176 of 232 fail, all with `E30600`**. 13 of
  them also show `E30047` / `E30071`, which disappear once visibility is fixed.
- With each file alone in 2026 and every import legacy, **232/232 pass**. No
  2026 syntax or semantics break was found; the work is visibility.
- The 176 failing files are exactly those with imports. They import 34 distinct
  modules (at least 118 inaccessible names).
- Adding `#language slang 2018` to those 34 modules, in the scratch copy, gives
  **232/232** under the 2026 default.
- All 232 compile at `Default` optimization with the same warning codes. Several
  Ahjo tests assert warning-free modules; no new warning code appeared in passing
  files.
- Slang that Ahjo generates at run time was covered only by its 7 committed
  snapshots. Ahjo's tests were not run.

## Open items

- **OPEN-1:** reflection ignores a `StructuredBuffer`'s declared data layout
  (offsets, sizes, strides). Recommendation: a separate issue; it predates this
  change and needs its own design. Alternative: widen this PR. Note that under
  `Std140DataLayout` the new column-major stride follows the (already wrong)
  reported size, where some shapes report the right stride today by accident.

## Cross-links

- Resolves #280.
- Extends the zero-value convention of
  [#119](2026-06-12-issue-119-valid-by-default-descriptions-design.md).
- Corrects the reason behind
  [#166](2026-08-01-issue-166-slang-support-design.md) OPEN-6.
- Same failure class as
  [#175](2026-08-02-issue-175-177-slang-reflection-completeness-design.md)
  (plausible wrong byte numbers).
- Extends the build step of
  [#171/#172](2026-11-06-issue-171-172-slang-shader-build-design.md).
