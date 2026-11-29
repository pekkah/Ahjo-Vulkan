Paired with `../specs/2026-11-28-issue-255-conformance-resources-design.md`.

# Issue #255: resource-carrying implementations and the gaps around them

> **2026-11-29: Revision 2, at the very end (steps R1 to R13), is the only work
> left.** It follows the review of PR #285, changes code from steps 1 to 20 and
> the earlier revision, and is **approved**. Everything above it is the record; do
> not run it again.

Branch: `issue-255-conformance-resources` (already checked out).

**Status.** Steps 1 to 18 and step 20 are **done**: they are the local WIP
commits on this branch. Their text is kept as the record; do not run them again.
**What is left is the revision at the end** (11R, 12R, 14R, 18R, 19R, 21R), which
changes some of that work and replaces steps 19 and 21. Notes under the affected
steps point to it.

> **The revision awaits the human's sign-off.** Start it only once the human has
> approved it. It redesigns what step 12 compares (spec E23, D10).

**Verification limit (user constraint, applies to every step):** only
`tests/Ahjo.Vulkan.Slang.Tests`, the driverless
`tests/Ahjo.Vulkan.Slang.Native.Tests` in step 21R, and scratch probes. No
solution-wide build or test, no `tests/Ahjo.Vulkan.Tests`, no benchmarks, no AOT
publish.

## 1. The scanner

New file `src/Ahjo.Vulkan.Slang/Internal/SlangOpaqueBitcast.cs`, namespace
`Ahjo.Vulkan.Slang.Internal`:

```csharp
internal static class SlangOpaqueBitcast
{
    internal static bool TryFind(ReadOnlySpan<uint> words, out uint resultId, out string produced);
}
```

- Walk instructions from word 5 (after the header). Word count is `word >> 16`,
  opcode `word & 0xFFFF`. A word count of 0, or one that runs past the end, stops
  the walk; a span shorter than 5 words returns `false`. No exceptions.
- Record result ids of `OpTypeImage` (25), `OpTypeSampler` (26),
  `OpTypeSampledImage` (27), `OpTypeAccelerationStructureKHR` (5341), and of
  `OpTypePointer` (32, operands: result id, storage class, type) whose storage
  class is not `PhysicalStorageBuffer` (5349). SPIR-V declares types before
  function bodies, so one pass is enough.
- On `OpBitcast` (124, operands: result type, result id, operand), if the result
  type was recorded, set `resultId` and `produced` and return `true`. First match
  wins.
- `produced` is one of `"an OpTypeImage"`, `"an OpTypeSampler"`,
  `"an OpTypeSampledImage"`, `"an OpTypeAccelerationStructureKHR"`,
  `"a logical pointer"`.
- `OpUntypedPointerKHR` and every other opcode stay unmatched. Do not widen the
  set: it is the set measured against `spirv-val` (spec E8).
- Name the constants; comment that the rule exists for spec E2 / #255 and goes
  away with the guard.

## 2. The guard

`src/Ahjo.Vulkan.Slang/SlangProgram.cs`, `Spirv(int)`, directly after the
existing size check (`size == 0 || size % 4 != 0`) and before
`_warnings = JoinDiagnostics(...)` and `_codeBlobs[entryPointIndex] = ...`:

- Build a `ReadOnlySpan<uint>` over `code`, call `SlangOpaqueBitcast.TryFind`.
- On a match: `code->release()`, then throw
  `new SlangCompilationException(message, text, innerException: null)` with

  ```
  Slang compilation failed: getEntryPointCode({entryPointIndex}) for entry point '{_entryPoints[entryPointIndex].Name}' produced invalid SPIR-V: OpBitcast %{resultId} yields {produced}. The known cause is an interface implementation that holds a texture, sampler, buffer or acceleration structure and is the only type conformance in the program; Slang skips error[E41014] for that case. Keep resources out of the implementation, or select the type at link time (extern struct / export struct). See "Resource-carrying implementations" in the Ahjo.Vulkan.Slang README.
  ```

- Nothing is cached and nothing lands in `Warnings`, so a second call generates
  again and throws again.
- No change to `SlangProgramBuilder.Link`, to reflection, or to public API.

## 3. XML doc corrections

- `SlangProgram.cs`, type remarks (lines 20-30) and `Spirv` remarks /
  `<exception>`: `Spirv` also refuses a module with the invalid cast (#255);
  `PerEntryPointUsage` reflection does not apply this check because it returns no
  code.
- `SlangProgramBuilder.cs:33-37`: replace "verified to link and emit valid SPIR-V
  for that same shader" with: it emits valid SPIR-V for that shader when the
  implementations hold plain data; for resource-carrying implementations see
  `AddTypeConformance`.
- `SlangProgramBuilder.AddTypeConformance` remarks: add one `<para>` with the
  restriction. One conformance to a resource-carrying type: `Link` succeeds and
  `SlangProgram.Spirv` throws. Two or more: Slang reports `error[E41014]` at
  `Spirv`. Alternatives: concrete type, link-time type, indices into global
  arrays.
- `SlangCompileRequest.TypeConformances` remarks: one sentence stating the same
  restriction and pointing to `AddTypeConformance`.

- `SlangCompilationException.cs` type summary: add that it is also thrown when the
  package refuses SPIR-V that Slang produced (#255).

## 4. Fixtures

Append to `tests/Ahjo.Vulkan.Slang.Tests/ShaderFixtures.cs`. All fragment entry
points are named `fragmentMain` and take
`float3 normal : NORMAL, float2 uv : TEXCOORD0`. The interface is
`interface ISurface { float4 shade(float3 normal, float2 uv); };`.

Implementations (bodies exactly as measured):

```slang
struct Glossy : ISurface
{
    float4 tint;
    Texture2D albedo;
    SamplerState samp;
    float4 shade(float3 normal, float2 uv) { return tint * albedo.Sample(samp, uv) * float4(normal, 1.0); }
};

struct Layered : ISurface
{
    float4 tint;
    Texture2D baseColor;
    Texture2D detail;
    Texture2D mask;
    SamplerState samp;
    float4 shade(float3 normal, float2 uv)
    {
        return tint * lerp(baseColor.Sample(samp, uv), detail.Sample(samp, uv), mask.Sample(samp, uv).r) * float4(normal, 1.0);
    }
};

struct Matte : ISurface
{
    float4 albedo;
    float4 shade(float3 normal, float2 uv) { return albedo * float4(uv, 0.0, 1.0); }
};
```

| Constant | Content |
|---|---|
| `InterfaceResourceSurfaceModule` | interface, `Glossy`, `Layered`, `Matte`, `ParameterBlock<ISurface> gSurface;`, `fragmentMain` returning `gSurface.shade(normal, uv)` |
| `InterfaceUnusedResourceModule` | interface; `struct Unused : ISurface` with the `Glossy` fields and body `return tint * float4(normal, 1.0);`; same block and entry point |
| `DynInterfaceResourceModule` | `dyn interface ISurface ...`, `Glossy`, same block and entry point |
| `ConcreteGlossyBlockModule` | interface, `Glossy`, `ParameterBlock<Glossy> gSurface;`, same entry point |
| `ConcreteLayeredBlockModule` | the same with `Layered` |
| `LinkTimeContractModule` | `module surfaceContract;` + `public interface ISurface { float4 shade(float3 normal, float2 uv); };` |
| `LinkTimeConsumerModule` | `module surfaceConsumer;` `import surfaceContract;` `extern struct Surface : ISurface;` `ParameterBlock<Surface> gSurface;` + entry point |
| `LinkTimeImplementationModule` | `module surfaceImplementation;` `import surfaceContract;` `Glossy` declared `public struct` with `public` fields and a `public` method, then `export public struct Surface : ISurface = Glossy;` |

| `SizedPayloadSurfaceModule` | `[anyValueSize(48)]` on the interface; `struct Wide : ISurface` with `float4 tint; float4 a; float4 b;` returning `tint * a * b`; `ParameterBlock<ISurface> gSurface;` + entry point |

XML summaries say what each pins; the resource ones cite #255.

## 5. Tests

### 5a. `tests/Ahjo.Vulkan.Slang.Tests/SlangResourceConformanceTests.cs` (new)

Driverless. Use `SlangCompiler.Create()`, `CreateSession(...)`, and
`session.Compile(new SlangCompileRequest { ... })` unless a builder is needed.

1. `Spirv_SingleResourceConformance_RefusesTheInvalidModule`, theory rows
   (`Glossy`, `None`, `Slang2026`), (`Glossy`, `Default`, `Slang2026`),
   (`Layered`, `None`, `Slang2026`), (`Layered`, `Default`, `Slang2026`),
   (`Glossy`, `None`, `Legacy`). Compile succeeds; `program.Reflection` has one
   set with one binding of type `SLANG_BINDING_TYPE_CONSTANT_BUFFER`;
   `Spirv(0)` throws `SlangCompilationException` whose `Message` contains
   `produced invalid SPIR-V` and `OpBitcast`; `Diagnostics` does not contain
   `E41014`; a second `Spirv(0)` throws again. The doc comment states: if this
   fails because Slang now reports `E41014`, retire the guard (step 6's file
   says how).
2. `Spirv_TwoConformancesWithAResource_ReportsE41014`, theory rows
   (`Glossy`, `Layered`) and (`Glossy`, `Matte`): `Diagnostics` contains
   `E41014`.
3. `Spirv_PlainConformanceNextToResourceImplementations_Emits`: conform `Matte`
   only in `InterfaceResourceSurfaceModule`; first word is
   `ShaderFixtures.SpirvMagic`.
4. `Spirv_UnreadResourceFields_AreRefusedOnlyWhenTheCastSurvives`:
   `InterfaceUnusedResourceModule`, conform `Unused`. `Optimization = None`
   throws as in test 1; `Optimization = Default` returns a module.
5. `Spirv_ConcreteBlock_BindingsMatchReflection`, theory over
   (`ConcreteGlossyBlockModule`, `Glossy`, 3 bindings) and
   (`ConcreteLayeredBlockModule`, `Layered`, 5 bindings). Each compiled **with**
   the conformance for its type (an unused conformance must not trip the guard).
   The set of `(set, binding)` from
   `SpirvDecorations.ReadDescriptorBindings(program.Spirv(0))` equals the set
   from reflection (`SetIndex(i)`, `Slot`) in both directions, has the stated
   size, and `MapBindings()` yields `UNIFORM_BUFFER` at slot 0, `SAMPLED_IMAGE`
   for each texture slot and `SAMPLER` for the last.
6. `Spirv_LinkTimeResourceType_BindingsMatchReflection`: builder composing
   `surfaceContract`, `surfaceConsumer`, `surfaceImplementation` (loaded with
   those module names, in that order, so imports resolve) plus the consumer's
   entry point, no conformance. Same equality as test 5, 3 bindings.
7. `LoadModule_DynInterfaceWithResourceMember_ReportsE33080`, theory over
   `Slang2026` and `Legacy`: `LoadModuleFromSource` throws with `Diagnostics`
   containing `E33080`.

8. `Reflection_AnyValueSize_ReportsTheEmittedBlockSize`:
   `SizedPayloadSurfaceModule`, conform `Wide`. `TryGetBufferLayout` for the
   block's `(set, slot)` reports `Size == 64`. From
   `SpirvDecorations.ReadMemberOffsets(program.Spirv(0))`, the offset of member 2
   of struct `Tuple_std140` (16) plus the largest offset in struct `_std140` plus
   4 equals 64. If the struct names differ, **stop and report**.

### 5b. `tests/Ahjo.Vulkan.Slang.Tests/SlangOpaqueBitcastTests.cs` (new)

Hand-built word arrays: header `{ 0x07230203, 0x00010500, 0, 100, 0 }`, then a
type declaration and an `OpBitcast`.

- Found, with the matching `produced` text and result id: result type image,
  sampler, sampled image, acceleration structure, pointer in `StorageBuffer` (12).
- Not found: pointer in `PhysicalStorageBuffer` (5349); result type
  `OpTypeInt`; an image type declared with no `OpBitcast`; a span of fewer than 5
  words; an instruction with word count 0; an instruction that overruns the span.

## 6. Upstream repro (not filed)

Do not file or comment anywhere upstream.

New `docs/upstream/slang-singleton-conformance-opaque-bitcast.slang`:

```slang
interface IShade
{
    float4 shade();
}

struct Textured : IShade
{
    Texture2D albedo;
    float4 shade() { return albedo.Load(int3(0, 0, 0)); }
}

struct Plain : IShade
{
    float4 color;
    float4 shade() { return color; }
}

ParameterBlock<IShade> gSurface;

[shader("fragment")]
float4 fragmentMain() : SV_Target
{
    return gSurface.shade();
}
```

New `docs/upstream/slang-singleton-conformance-opaque-bitcast.md`, in the shape
of `slang-getbindingrangeimageformat-crash.md`:

- Run with the staged compiler `native/slang/tool/<rid>/slangc`:
  `slangc slang-singleton-conformance-opaque-bitcast.slang -target spirv -profile spirv_1_5 -entry fragmentMain -stage fragment -conformance "Textured:IShade=0" -o out.spv`
  then `spirv-val --target-env vulkan1.2 out.spv`.
- Results on `v2026.22`, win-x64 and linux-x64, 3/3, identical output hashes:
  - `Textured` alone: exit 0, no diagnostic, `spirv-val` fails with `Expected
    Result Type to be a pointer or int or float vector or scalar type: Bitcast`.
  - add `-conformance "Plain:IShade=1"`: `error[E41014]`.
  - `Plain` alone: valid.
- Same at `-std 2018` and `-std 2026`, `-O0` and `-O1`.
- Second form: replace the block with `uniform uint gId;`,
  `StructuredBuffer<uint4> gData;` and
  `createDynamicObject<IShade>(gId, gData[0]).shade()`; same three results.
- "Source reading" section: spec E6, labelled as not verified by building Slang,
  including shader-slang/slang#12459 and that `v2026.23` is source-identical in
  the two files but unmeasured.
- "Prior art upstream": the three upstream tests in spec E6 use two or more
  implementations; searched 2026-11-28, no matching open issue; not filed.
- "When to remove the guard": when a pinned Slang reports `E41014` (or emits
  valid SPIR-V) for the `Textured`-only command. Delete
  `Internal/SlangOpaqueBitcast.cs`, its call in `SlangProgram.Spirv` and
  `SlangOpaqueBitcastTests.cs`; update test 5a.1 to the new behaviour; keep the
  fixtures.

`docs/upstream/README.md`: add a table row for
`slang-singleton-conformance-opaque-bitcast.{md,slang}` — shader-slang/slang; not
filed; tracked as #255; guard `SlangProgram.Spirv` /
`SlangOpaqueBitcast`; measured 2026-11-28 on `v2026.22`. In "Re-testing after a
version bump", note that this repro needs only the staged `slangc` and
`spirv-val`.

Before committing the `.slang` file, run the three commands once with
`native/slang/tool/win-x64/slangc.exe` and confirm the three results.

## 7. Package docs

`src/Ahjo.Vulkan.Slang/README.md`:

- Lines 207-209: say `AddTypeConformance` is the route that works for that shape
  when the implementations hold plain data.
- New `#### Resource-carrying implementations` subsection at the end of
  "Specializing an interface-typed `ParameterBlock`" (before "Reflection-driven
  layouts"):
  - the restriction and the two refusals (this package's, with one conformance;
    Slang's `E41014`, with two or more; some field kinds report `E41014`,
    `E56004` or `E99997` even with one);
  - alternatives: concrete `ParameterBlock<Glossy>`; link-time type, with a short
    `extern struct` / `export public struct ... = Glossy` snippet and the builder
    composition; `uint` indices into global arrays, which reflect as `Unbounded`
    and need `MapBindings(capacity)`;
  - `dyn interface` to get `E33080` at load, and `[anyValueSize(N)]`, which does
    the same and fixes the reflected size (below);
  - `SLANG_RUN_SPIRV_VALIDATION=1` as a way to have Slang validate its own output
    while debugging;
  - **Block size caveat:** without `[anyValueSize(N)]`, reflection reports 32
    bytes for an interface-typed block whatever the implementations hold; the
    shader reads 16 bytes plus the largest payload (64 for three `float4`s, 96
    for `float4` + `float4x4`). Declare `[anyValueSize(N)]` with `N` at least the
    largest payload: reflection then reports `16 + N`, matching the emitted
    block, and a larger implementation fails with `E41019`. This applies to the
    index alternative too. Show the attribute in a snippet.
  - Do not mention `DescriptorHandle` as an alternative.
- "What this package does not do yet": one bullet linking to the subsection.

`src/Ahjo.Vulkan.Slang/CLAUDE.md`:

- Point 2 of "Do not add a `Specialize` method" (lines 137-140): the verified
  shape has `float4`-only implementations; point to the new section.
- Point 3 (lines 141-145): "specialization-invariant" is about the reflected
  layout, whose size is not the emitted size (see the new section).
- New section `## Resource-carrying implementations (#255)` before "Reflection —
  eleven rules": the defect (one conformance, opaque or logical-pointer
  `OpBitcast`, both RIDs, byte-identical), the guard and why it is post-emit and
  unconditional, the instruction not to widen or replace it with a field-kind
  predicate (spec "Why not"), the retirement condition and the repro path, the
  block-size caveat (spec E7.1) and the unreported heap (spec E7.2).
- Leave the "eleven rules" count and numbering unchanged.

`docs/design/specs/2026-08-01-issue-166-slang-support-design.md`: add a short
note dated with the implementation date directly after E14's last bullet and
after D9 point 2, without editing the existing text: the conformance route was
measured valid for plain-data implementations only; on `v2026.22` a single
conformance to a resource-carrying implementation emits invalid SPIR-V; link to
the issue-255 spec.

In every corrected statement (this step and step 3), say "on `v2026.22`". Do not
state that an older pin was or was not affected: that is unmeasured (spec E6).

Then run `python tools/sync-codex.py` and `python tools/sync-codex.py --check`;
commit the regenerated `AGENTS.md` with the change.

No `docs/benchmarks.md` change and no benchmark: nothing here is on a per-frame
path.

## 8. Verify

1. `dotnet test --project tests/Ahjo.Vulkan.Slang.Tests/Ahjo.Vulkan.Slang.Tests.csproj -c Release`
   — all tests pass, with zero warnings. Leave `AHJO_VULKAN_TIER` unset. Because the guard is
   unconditional, the whole project passing is the evidence that it stays silent
   on every existing fixture; do not narrow the run with `--filter` for this
   final pass.
2. If any existing test trips the guard, **stop and report** with the shader and
   the `spirv-val` output. Do not adjust the predicate on your own.
3. `python tools/sync-codex.py --check` exits 0.
4. The three repro commands of step 6.

PR description: name the behaviour change (`SlangProgram.Spirv` now throws where
it returned an invalid module), list the spec's OPEN items, `Closes #255`.

Include the downstream impact for the release notes (spec E10), in these terms:

- Two of the Ahjo engine's tests assert a non-empty result for such a program and
  will throw once it takes this change (by code reading, not run).
- None of its production shaders uses an interface-typed block or global.
- The guard's predicate matched none of the 197 modules built from its shaders
  (reported by the requesting session, not re-run).

The Ahjo repository is private and this one is public: keep to aggregate facts.
No commit hashes, and no file, type or test names from it, in the PR or in any
committed file.

---

# Steps 9 to 21

Design: spec W0, E11 to E22; decisions D5, D6, D7, D9, D10, D11. D8 is not
shipped. The whole of steps 10 to 16 and the tests of step 18 were prototyped
together on top of the WIP commit (spec E22): 323 tests, all passing. The
prototype is not the implementation; write the code from this plan.

Nothing is filed upstream, and no other Slang version is measured. Do not add a
check for any shape in spec E20.

## Done work that these steps change

| Done step or test | What it produced | Changed by |
|---|---|---|
| 2 | "Nothing is cached ... a second call generates again and throws again", and the code comment saying so | 10: the failure is cached and rethrown (needed by D10's pass) |
| 3 | XML docs: `Spirv` generates one entry point | 10, 12 |
| 4, `SizedPayloadSurfaceModule` | doc comment states the block-size equality generally | 9 |
| 5, `Reflection_AnyValueSize_ReportsTheEmittedBlockSize` | the same, in its doc comment | 9 |
| 5a.1 | second `Spirv(0)` throws again; its comment says nothing is cached | assertion unchanged and passing; comment replaced by 10 |
| 6 | "When to remove the guard" names the unoptimized half of one test | 20 |
| 7, README | "Block size: declare `[anyValueSize(N)]`" paragraph (**false in general**); no mention of handles | 9, 19 |
| 7, `CLAUDE.md` | "Block size ... Not fixed here" (**false in general**), "Unreported heap ... Not fixed here"; "leave the eleven rules count unchanged" | 9, 19 |
| 7, "What this package does not do yet" | bullet | 19 |
| 8 | verification and PR description | replaced by 21 |

Behaviour that changes beyond steps 1 to 8: the first `Spirv` call generates every
entry point (10, 12); `TryGetBufferLayout` can throw (13); entry-point uniforms
appear in reflection and the push members can throw (14).

Tests from step 5, and every existing test, pass unchanged.

## 9. Correct the false block-size text

- `src/Ahjo.Vulkan.Slang/README.md`, "Resource-carrying implementations": replace
  the sentence "Reflection then reports `16 + N`, matching the emitted block, and
  an implementation larger than `N` fails with `error[E41019]`" with: "Reflection
  then reports `16 + N` for the value. That matches the shader only when `N` is a
  multiple of 16 and the value starts on a 16-byte boundary; other sizes and
  placements, and some structured-buffer elements, are still reported wrongly on
  `v2026.22`. An implementation larger than `N` fails with `error[E41019]`."
  In the same section, delete "and also fixes the reflected block size, below"
  from the sentence about `[anyValueSize(N)]` avoiding `E33080`.
- `src/Ahjo.Vulkan.Slang/CLAUDE.md`, "Block size" bullet: replace "With the
  attribute, reflection reports `16 + N`, equal to what is emitted" with the same
  two conditions, citing spec E11. In point 3 of the `Specialize` list, leave the
  pointer as it is.
- `python tools/sync-codex.py`, which regenerates `AGENTS.md`.
- Doc comments only, no test change: in
  `tests/Ahjo.Vulkan.Slang.Tests/ShaderFixtures.cs` (the `[anyValueSize(48)]`
  fixture) and `SlangResourceConformanceTests.cs`
  (`Reflection_AnyValueSize_ReportsTheEmittedBlockSize`), say that the equality
  holds for the shape the test builds, not for every `N` and placement.
- Check, which must print nothing:
  `grep -rnE "matching the emitted block|equal to what is emitted|also fixes the reflected block size" src/Ahjo.Vulkan.Slang --include=*.md`

## 10. One generation pass (D10)

`src/Ahjo.Vulkan.Slang/SlangProgram.cs`:

- Per entry point, hold the code blob or the failure (`Message` and
  `Diagnostics` of the `SlangCompilationException`).
- Private `Generate(int entryPointIndex)`: today's body of `Spirv` from
  `getEntryPointCode` through caching, including the `E50100` message, the size
  check and the D1 guard, then step 11's check. A `SlangCompilationException` is
  recorded and not thrown. Any other exception propagates and records nothing.
  Warnings are appended once, on success.
- `internal void GenerateAll()`: `Generate` every entry point not yet attempted,
  in index order.
- `internal bool TryGetModule(int entryPointIndex, out ReadOnlySpan<uint> words)`:
  the generated module whether or not step 12 refuses it; `false` for a recorded
  failure or an entry point not yet attempted. Used by step 15 and by tests.
- `Spirv(int)`: validate as today; `GenerateAll()`; a recorded failure throws
  `new SlangCompilationException(message, diagnostics, innerException: null)`
  with the recorded strings; then step 12's check; then return the span.
- `Dispose` releases every cached blob, as today.
- XML docs: the first `Spirv` call generates every entry point; a failure is
  remembered and rethrown; a crash or hang in code generation (spec E17) can now
  come from a call for a different entry point; `Warnings` gains every entry
  point's warnings at that first call. `PerEntryPointUsage` reflection is
  unchanged.
- Three comments from the done steps become false. Replace each:
  - `SlangProgram.cs`, XML docs of `Spirv`, "Code is generated once per index and
    cached, so repeated calls return the same span." with "The first call
    generates code for every entry point; modules and failures are cached, so a
    repeated call returns the same span or throws the same exception."
  - `SlangProgram.cs`, the comment above the guard, "Checked before the blob is
    cached, so a second call generates again and refuses again." with "Checked
    before the blob is cached; the refusal is recorded and rethrown."
  - `tests/Ahjo.Vulkan.Slang.Tests/SlangResourceConformanceTests.cs`, "Nothing is
    cached on refusal: the second call refuses again." with "The refusal is
    cached: the second call throws it again." The assertion stays.

## 11. The copy check (D11)

> The matching rule below is corrected by **11R**.

New file `src/Ahjo.Vulkan.Slang/Internal/SlangMismatchedCopy.cs`:

```csharp
internal static class SlangMismatchedCopy
{
    internal static bool TryFind(ReadOnlySpan<uint> words, out uint resultId);
}
```

- Same walk and failure rules as `SlangOpaqueBitcast` (never throws).
- Record type declarations: `OpTypeArray` (28: element, length id),
  `OpTypeStruct` (30: members), and the opcode of every other type id; `OpConstant`
  (43) values for array lengths.
- Record the result type of these value instructions only: `OpUndef` (1),
  `OpConstant` (43), `OpConstantComposite` (44), `OpConstantNull` (46), `OpFunctionParameter` (55),
  `OpFunctionCall` (57), `OpLoad` (61), `OpCompositeConstruct` (80),
  `OpCompositeExtract` (81), `OpCompositeInsert` (82), `OpCopyObject` (83),
  `OpSelect` (169), `OpPhi` (245), `OpCopyLogical` (400).
- On `OpCopyLogical` (result type, result id, operand): report it if the result
  type is not a struct or array; or if the operand's type is recorded and is the
  same id, or does not logically match (same opcode; arrays: equal constant length
  and matching or identical elements; structs: same member count, each pair
  matching or identical; bounded recursion). **An unrecorded operand type with an
  aggregate result type is not reported.**
- Do not add this to `SlangOpaqueBitcast`: step 1's "do not widen" stands.

Called from `Generate` after the D1 check (cast first, then copy; no measured
module trips both). On a match, release the blob and record:

```
Slang compilation failed: getEntryPointCode({entryPointIndex}) for entry point '{name}' produced invalid SPIR-V: OpCopyLogical %{resultId} copies between types that do not logically match. The known cause is reading an interface-typed field from an element of an RWStructuredBuffer or RasterizerOrderedStructuredBuffer; use a StructuredBuffer, or a read/write buffer of the interface type itself. See "Generated modules this package refuses" in the Ahjo.Vulkan.Slang README.
```

## 12. Stages that disagree (D10)

> **Superseded by 12R** except for the message: the comparison described here
> refuses valid programs (spec E23).

New file `src/Ahjo.Vulkan.Slang/Internal/SlangBlockLayout.cs`: from one module,
for every variable of storage class `Uniform` (2) or `StorageBuffer` (12) with
both `DescriptorSet` and `Binding`, key `(set, binding, OpName)` to a map from
member path to `(Offset, ArrayStride)`. Walk structs (member names from
`OpMemberName`, else the index) and arrays (path suffix `[]` carrying the
`ArrayStride`); do not follow pointers; depth limit 32. Push-constant variables
are not read.

`SlangProgram.Spirv`: once per program, after `GenerateAll`, compare every pair of
generated modules: for each key in both, every path in both must have equal
`(Offset, ArrayStride)`. Every entry point in a conflicting pair is refused;
`Spirv` for it throws

```
Slang compilation failed: entry points '{a}' and '{b}' were generated with different layouts for one block: set {set} binding {binding} ('{variable}'), member '{path}' is at offset {x} (array stride {sx}) in one and {y} ({sy}) in the other. A pipeline using both would read the same buffer two ways. The known cause is an interface value in a buffer whose interface declares no [anyValueSize(N)]; declare it.
```

with empty `Diagnostics`. Compare only paths present in both. Do not compare
block extents. An entry point with a recorded failure takes no part and does not
make others fail. A refused module stays cached.

## 13. Refuse unreportable interface layouts (D5)

`src/Ahjo.Vulkan.Slang/SlangBufferLayout.cs`: add
`internal string? Refusal { get; init; }`.

`src/Ahjo.Vulkan.Slang/SlangReflection.cs`:

- New private static method called from `BuildBufferLayout` for both return paths:
  `bool CheckInterfaces(SlangReflectionTypeLayout* typeLayout, string path, ref string? refusal, int depth)`.
  It returns whether the type holds an interface value and records the first
  failed clause. Walk only these kinds; every other kind returns `false` without
  descending:
  - `SLANG_TYPE_KIND_INTERFACE`:
    `spReflectionType_FindUserAttributeByName(type, "anyValueSize"u8)` on
    `spReflectionTypeLayout_GetType(typeLayout)`. Not
    `spReflectionType_GetUserAttributeCount` (it returns 0 here). Clause 1: the
    attribute is present, and the `UNIFORM` size minus 16 is at least 16 and a
    multiple of 16.
  - `SLANG_TYPE_KIND_STRUCT`: recurse into every field. For a field holding one:
    clause 2, its struct-relative `UNIFORM` offset is a multiple of 16; clause 3,
    if the field is a struct, its `UNIFORM` size is a multiple of 16.
  - `SLANG_TYPE_KIND_ARRAY`: recurse into the element. Clause 4:
    `spReflectionTypeLayout_GetElementStride(typeLayout, UNIFORM)` is a multiple
    of 16.
  - Past `MaxMemberDepth`, return `false`; `AppendMembers` already throws there.
- `BuildBufferLayout` gains `bool isPushConstant`. Clause 5, only when `false`:
  an element holding an interface value has a size that is a multiple of 8.
- Compare offsets, sizes and strides as `nuint`; Slang's sentinels fail the clause.
- Nothing throws during construction.
- `TryGetBufferLayout`: a matching layout with a `Refusal` throws
  `NotSupportedException(refusal)`; `false` still means no layout at that key.
- `internal bool TryGetBufferLayoutUnchecked(uint set, uint slot, [NotNullWhen(true)] out SlangBufferLayout? layout)`:
  today's behaviour, for tests.

Message:

```
Buffer '{name}' holds a value of an interface type, and Slang reflection cannot report its layout: {clause}. Declare [anyValueSize(N)] on the interface that types the value (a base interface's attribute does not count), with N a multiple of 16 and at least the largest implementation's size, and start every member that holds such a value on a 16-byte boundary. See "Interface values in buffers" in the Ahjo.Vulkan.Slang README.
```

Clause texts:

1. `interface '{type}' at '{path}' declares no [anyValueSize(N)]` /
   `[anyValueSize] on interface '{type}' gives a payload of {n} bytes, not a multiple of 16 that is at least 16`
   (`{n}` is the reflected size minus 16; `{type}` is `spReflectionType_GetName`;
   `{path}` starts at the buffer name and appends `.field` and `[]`)
2. `member '{path}' is at offset {offset}, not a multiple of 16`
3. `struct member '{path}' has size {size}, not a multiple of 16`
4. `array '{path}' has element stride {stride}, not a multiple of 16`
5. `the element size {size} is not a multiple of 8`

XML docs: `<exception cref="NotSupportedException">` on `TryGetBufferLayout`, with
the remark that a `Try` method throws because the layout exists and cannot be
reported; `SlangBufferLayout.Size` points to it. Cite spec E11 / E12; the clauses
are measured, not derived.

## 14. Entry-point scopes (D9)

> **14R** adds a sentinel check to this step.

`src/Ahjo.Vulkan.Slang/SlangReflection.cs`.

- `Walk` gains `uint slotShift = 0`, `uint? blockSpaceBase = null` and
  `ShaderStages? stages = null`:
  - every listed descriptor range and every binding-range fact key uses
    `slot + slotShift`; the synthesized block buffer stays at slot 0;
  - a recursion into a `ParameterBlock` uses
    `(blockSpaceBase ?? absoluteSet) + subObjectSpaceOffset`, passes `slotShift`
    on, passes `blockSpaceBase: null`, and passes `stages` on;
  - `PendingBinding` gains `ShaderStages? FixedStages`; `ApplyStages` uses it, in
    both attribution modes, instead of the union or the metadata query.
- `CollectSpaceCorrections` and `CollectBindingRangeFacts` skip
  `SLANG_BINDING_TYPE_VARYING_INPUT` and `..._VARYING_OUTPUT` ranges, beside the
  three types they skip today. `CollectBindingRangeFacts` takes `slotShift`.
- After the global walk, for each entry point `i`:
  - `scope = spReflectionEntryPoint_getVarLayout`; `type` = its type layout.
  - `slotBase` = its offset under `DESCRIPTOR_TABLE_SLOT`; `spaceBase` = its
    offset under `SUB_ELEMENT_REGISTER_SPACE`.
  - If the kind is `== SLANG_TYPE_KIND_CONSTANT_BUFFER` (test equality, rule 10's
    reason): it is a push block if any category from
    `spReflectionTypeLayout_GetCategoryCount` / `GetCategoryByIndex` is
    `PUSH_CONSTANT_BUFFER`; continue with `GetElementTypeLayout(type)`. If it is
    not a push block, throw `NotSupportedException`:
    `Entry point '{name}' has a uniform scope that is a constant buffer but not a push-constant block. This package has not measured that shape and does not reflect it.`
    (No probed graphics or compute shape produces this; spec E22.)
  - If the kind is not `STRUCT`, skip the entry point.
  - `Walk(type, absoluteSet: 0, isParameterBlockElement: false, scopeName: "", scopeIsSpecializable: false, state, slotShift: slotBase, blockSpaceBase: spaceBase, stages: entry point's stage)`.
- Push constants. Count blocks: the global one (as today) plus each entry push
  block.
  - Exactly one, an entry block: one range, `Name` = entry point name, `Offset` 0,
    `Size` = the element's `UNIFORM` size (same sentinel checks as today),
    `Stages` = that entry point's stage; layout
    `BuildBufferLayout(element, name, isPushConstant: true)`.
  - Exactly one, global: as today, building the layout with
    `isPushConstant: true`.
  - More than one, with at most one global: store a refusal.
    `PushConstantRanges` and `TryGetPushConstantLayout` throw
    `NotSupportedException`:
    `This program has more than one push-constant block ({names}). Slang starts every one at byte 0, so vkCmdPushConstants cannot give stages different values. Put the data in one global [[vk::push_constant]] block and declare no entry-point uniform data.`
  - Two or more global blocks: the existing construction-time refusal, unchanged.
- The one block's layout has a `Refusal` (step 13): both push members throw it.
- Both refusals are thrown when the members are read, not during construction.
- XML docs on `PushConstantRanges` (its program-union remark now applies to a
  global block only), `TryGetPushConstantLayout`, `Bindings`.

## 15. The bindless heap, on request (D6)

New file `src/Ahjo.Vulkan.Slang/SlangBindlessHeap.cs`:

```csharp
public sealed class SlangBindlessHeap
{
    internal SlangBindlessHeap(uint set, SlangBindlessBinding[] bindings);

    public uint Set { get; }
    public ReadOnlySpan<SlangBindlessBinding> Bindings { get; }   // ordered by Slot, then Type
}
```

New file `src/Ahjo.Vulkan.Slang/SlangBindlessBinding.cs`:

```csharp
public readonly record struct SlangBindlessBinding
{
    public uint Slot { get; init; }
    public SlangBindingType Type { get; init; }
    public ShaderStages Stages { get; init; }
}
```

There is one entry per distinct `(Slot, Type)`; a slot appears more than once
exactly when handles of several descriptor types share it.

New file `src/Ahjo.Vulkan.Slang/Internal/SlangDescriptorHeap.cs`:
`internal static class SlangDescriptorHeap` with

```csharp
internal static void Collect(
    ReadOnlySpan<uint> words, uint set, ShaderStages stage,
    SortedDictionary<(uint Slot, SlangBindingType Type), ShaderStages> into);
```

- One pass over the module (same walk rules as `SlangOpaqueBitcast`). Take every
  `OpVariable` decorated `DescriptorSet == set` that also has a `Binding`; unwrap
  `OpTypeArray` / `OpTypeRuntimeArray` from the pointee; OR `stage` into the
  entry. Do not match on the name `__slang_resource_heap`.
- Classification:

| Pointee | `SlangBindingType` |
|---|---|
| `OpTypeSampler` | `SAMPLER` |
| `OpTypeSampledImage` | `COMBINED_TEXTURE_SAMPLER` |
| `OpTypeImage`, `Dim` Buffer (5), `Sampled` 1 / 2 | `TYPED_BUFFER` / `MUTABLE_TYPED_BUFFER` |
| `OpTypeImage`, `Dim` SubpassData (6) | `INPUT_RENDER_TARGET` |
| `OpTypeImage`, other `Dim`, `Sampled` 1 / 2 | `TEXTURE` / `MUTABLE_TETURE` |
| `OpTypeAccelerationStructureKHR` | `RAY_TRACING_ACCELERATION_STRUCTURE` |
| `OpTypeStruct`, storage class `StorageBuffer`, or decorated `BufferBlock` | `RAW_BUFFER` |
| `OpTypeStruct`, otherwise | `CONSTANT_BUFFER` |

- Anything else, including an image with `Sampled` 0, throws
  `NotSupportedException` naming the variable's result id. Never guess a type.
- Read-only and read-write storage buffers both report `RAW_BUFFER`: Vulkan has
  one descriptor type for them.

`src/Ahjo.Vulkan.Slang/SlangReflection.cs`:
`public bool TryGetBindlessHeap([NotNullWhen(true)] out SlangBindlessHeap? heap)`.

- `spReflection_getBindlessSpaceIndex(GetLayout(_program.LinkedComponent))`;
  negative returns `false` without generating code.
- If a reflected binding set (step 14 included) equals that index, throw
  `NotSupportedException` (no probed program does this):
  `Slang's bindless space index {index} is also a reflected descriptor set, so the heap's bindings cannot be told apart from the program's.`
- `_program.GenerateAll()`; for every entry point `e`: if `TryGetModule(e, out words)`
  is true, `Collect(words, index, _entryPoints[e].Stage, ...)`; otherwise call
  `_program.Spirv(e)`, which throws the recorded failure. Never take the words
  from `Spirv`, which also applies step 12.
- Nothing collected returns `false`. Cache the result, positive or negative, only
  after every entry point succeeded. A disposed program throws
  `ObjectDisposedException`, cached result or not.
- Independent of `SlangStageAttribution`.
- XML docs: compiles every entry point; throws the recorded
  `SlangCompilationException` of any entry point that cannot generate, even for a
  program with no handle; still answers when `Spirv` refuses entry points for
  disagreeing layouts; the set is not part of `Bindings`, `DescriptorSetCount` or
  `SetLayoutSlotCount`; a pipeline layout needs
  `max(SetLayoutSlotCount, heap.Set + 1)` slots; `false` also covers
  acceleration-structure handles (device addresses, no descriptor) and
  `spvDescriptorHeapEXT` (no descriptor set).
- `SetLayoutSlotCount` remarks: add the same sentence about the heap.

## 16. The heap mapper (D6)

`src/Ahjo.Vulkan.Slang/SlangVulkanMapping.cs`:

```csharp
public static DescriptorBinding[] MapBindings(this SlangBindlessHeap heap, SlangUnboundedCapacity capacity);
```

- Null arguments throw `ArgumentNullException`.
- Group the entries by slot and map each `Type` with `MapBindingType`. If one slot
  yields more than one distinct `VkDescriptorType`, throw `NotSupportedException`
  before calling `capacity`:
  `Descriptor heap binding {slot} (set {set}) holds {types joined by ", "}. One Vulkan binding can hold several descriptor types only as VK_DESCRIPTOR_TYPE_MUTABLE_EXT (VK_EXT_mutable_descriptor_type), which Ahjo.Vulkan does not support. Build this set layout yourself, or use handles whose descriptor types do not share a binding.`
  with the types written as `VkDescriptorType` names.
- Otherwise each slot becomes one `DescriptorBinding` with that `VkDescriptorType`,
  the union of its entries' `Stages`,
  `Count = capacity(new SlangDescriptorBinding { Slot, Type, Stages, Name = "__slang_resource_heap", Count = SlangDescriptorCount.Unbounded })`
  (the slot's first `Type`), and no `BindingFlags` (as `MapBinding(binding, count)` documents). A
  zero capacity throws `ArgumentOutOfRangeException`.
- Update the `SlangUnboundedCapacity` remarks to name this caller too.

## 17. Export drift list

`tests/Ahjo.Vulkan.Slang.Native.Tests/SlangExportDriftTests.cs`: add these five,
in the file's comment style. They are the only `SlangApi.sp*` calls steps 13 to
15 add (compared on the prototype).

- `spReflection_getBindlessSpaceIndex`
- `spReflectionType_FindUserAttributeByName`
- `spReflectionEntryPoint_getVarLayout`
- `spReflectionTypeLayout_GetCategoryCount`
- `spReflectionTypeLayout_GetCategoryByIndex`

Do not add the three older omissions the spec lists under "Decided items".

## 18. Tests

> **18R** adds to this step.

`tests/Ahjo.Vulkan.Slang.Tests`, all driverless, default session unless stated.
Fixtures go in `ShaderFixtures.cs`. A test that compiles a second source in the
same session gives it its own `ModuleName` (Slang answers `E38202` otherwise).
`SpirvDecorations.cs`: add
`ReadArrayStrides` returning `(string ElementStructName, uint Stride)` for every
`ArrayStride` whose array element is a struct.

In the sources below, `FS` is
`[shader("fragment")] float4 fragmentMain(float2 uv : TEXCOORD0` and `VS` is
`[shader("vertex")] float4 vertexMain(float3 p : POSITION`.

### 18a. `SlangExistentialLayoutTests.cs` (new)

A helper `ExistentialSurface(int? anyValueSize, bool wide, string shape)`: the
optional `[anyValueSize(N)]` line, `interface ISurface { float4 shade(); };`, one
of

```slang
struct Impl : ISurface { float a; float4 shade() { return float4(a); } };                       // narrow
struct Impl : ISurface { float4 a; float4 b; float4 c; float4 shade() { return a * b * c; } };  // wide
```

and one shape. Entry point `fragmentMain`; shapes that index take
`float4 p : SV_Position`.

| Shape | Declarations | Body |
|---|---|---|
| `Block` | `ParameterBlock<ISurface> gSurface;` | `gSurface.shade()` |
| `TrailingInt` | `struct Params { float4 before; ISurface surface; int after; }; ConstantBuffer<Params> gParams;` | `gParams.before * gParams.surface.shade() * float(gParams.after)` |
| `LeadFloat` | `struct Params { float before; ISurface surface; float after; }; ParameterBlock<Params> gParams;` | `gParams.surface.shade() * gParams.before * gParams.after` |
| `Array` | `struct Params { ISurface surfaces[2]; float4 after; }; ParameterBlock<Params> gParams;` | `gParams.surfaces[uint(p.x) & 1].shade() * gParams.after` |
| `Structured` | `StructuredBuffer<ISurface> gSurfaces;` | `gSurfaces[uint(p.x)].shade()` |
| `StructuredFloat2` | `struct Params { ISurface s; float2 b; }; StructuredBuffer<Params> gItems;` | `gItems[uint(p.x)].s.shade() * gItems[uint(p.x)].b.x` |
| `StructuredInt` | `struct Params { ISurface surface; int after; }; StructuredBuffer<Params> gItems;` | `gItems[uint(p.x)].surface.shade() * float(gItems[uint(p.x)].after)` |
| `StructuredLead` | `struct Params { float2 x; ISurface s; float after; }; StructuredBuffer<Params> gItems;` | `gItems[uint(p.x)].s.shade() * gItems[uint(p.x)].x.x * gItems[uint(p.x)].after` |

Each conforms `Impl`. Three more fixtures:

- generic: `[anyValueSize(48)]`, `struct Impl : ISurface { float4 a; float4 shade() { return a; } };`,
  `struct Wrap<T> { T value; int after; };`, `ConstantBuffer<Wrap<ISurface>> gParams;`,
  body `gParams.value.shade() * float(gParams.after)`;
- inherited: `[anyValueSize(48)] interface IBase { float4 base_(); };`
  `interface ISurface : IBase { float4 shade(); };`, a wide `Impl` that also
  defines `base_()` returning `a`, shape `Block`;
- two interfaces: `[anyValueSize(48)]` on `ISurface` only,
  `interface IOther { float4 other(); };`, `Impl : ISurface` with `float4 a;`,
  `Oth : IOther` with `float4 a; float4 b; float4 c;`,
  `struct Params { ISurface surface; IOther second; int after; };`
  `ConstantBuffer<Params> gParams;`, body multiplying all three; conform both.

A block extent for `Block` is read as in step 5a.8. Element struct names:
`Params_std140`, `Params_std430`, `Wrap_std140`, and `Tuple_std140` /
`Tuple_std430` where the element is the interface.

1. `Reflection_ReportableInterfaceLayout_MatchesTheEmittedSpirv`, theory: assert
   the size and that every top-level member offset equals `ReadMemberOffsets`;
   structured shapes: `Size` equals the element's `ArrayStride`.

   | Attribute, payload, shape | Size |
   |---|---|
   | 48, wide, `Block` | 64 |
   | 16, narrow, `TrailingInt` | 64 |
   | 32, narrow, `Array` | 112 |
   | 48, wide, `Structured` | 64 |
   | 16, narrow, `StructuredFloat2` | 40 |
   | generic fixture | 80 |

2. `Reflection_WrongInterfaceLayout_IsRefused`, theory: the refusal with the
   clause text, **and** as a precondition that `TryGetBufferLayoutUnchecked`
   disagrees with the SPIR-V. Doc comment: a precondition failure after a Slang
   bump means shader-slang/slang#12092 or #14181 moved; re-measure spec E11.

   | Case | Clause | Unchecked against SPIR-V |
   |---|---|---|
   | none, wide, `Block` | 1 | size 32, block extent 64 |
   | 8, narrow, `TrailingInt` | 1 | `after` 40 against 48 |
   | 48, wide, `LeadFloat` | 2 | `surface` 4 against 16 |
   | 16, narrow, `StructuredInt` | 5 | size 36, stride 40 |
   | inherited | 1 | size 32, block extent 64 |
   | two interfaces | 1 | `after` 96 against 128 |

3. `Reflection_UnprovableInterfaceLayout_IsRefusedConservatively`: (none, narrow,
   `Block`), (8, narrow, `Block`), (16, narrow, `StructuredLead`). Refusal only;
   these matched the SPIR-V when measured, so no disagreement precondition.
4. `Reflection_RefusedBuffer_StillReportsItsBinding`.

### 18b. `SlangGenerationTests.cs` (new): steps 10 to 12

1. `Spirv_AFailure_IsCachedAndRethrownIdentically`: step 5's `Glossy` single
   conformance: `Reflection` succeeds, then `Spirv(0)` throws twice with
   identical `Message` and `Diagnostics`.
2. `Spirv_ReadOfAnInterfaceFieldFromReadWriteMemory_IsRefused`, rows
   `RWStructuredBuffer<Item>` (compute) and
   `RasterizerOrderedStructuredBuffer<Item>` (fragment, index
   `uint(p.x)`), both at `None` and `Default`: `Message` contains
   `OpCopyLogical`. Compute source:

   ```slang
   [anyValueSize(16)] interface IShade { float4 shade(); }
   struct Plain : IShade { float value; float4 shade() { return float4(value); } }
   struct Item { IShade shading; float4 tint; }
   RWStructuredBuffer<Item> gItems;
   RWStructuredBuffer<float4> gOutput;
   [shader("compute")] [numthreads(1, 1, 1)]
   void computeMain(uint3 id : SV_DispatchThreadID) { gOutput[id.x] = gItems[id.x].shading.shade(); }
   ```

3. `Spirv_ReadOnlyOrUntouchedInterfaceMemory_Emits`: the same with
   `StructuredBuffer<Item>`; with the body reading `gItems[id.x].tint`; and with
   `RWStructuredBuffer<IShade>`; each at `None` and `Default`.
4. `MismatchedCopy_UnitCases`, over hand-built words: scalar result type;
   struct result with a struct operand of different member count; matching
   distinct structs (not reported); identical type ids (reported); aggregate
   result with an operand defined by no listed opcode (not reported); truncated
   input.
5. `Spirv_StagesWithDifferentLayouts_AreRefused`, at `None` and `Default`:
   conform `Small`:

   ```slang
   interface ISurface { float4 shade(); };
   struct Small : ISurface { float a; float4 shade() { return float4(a); } };
   struct Huge : ISurface { float4x4 m; float4x4 n; float4 shade() { return mul(m, n[0]); } };
   struct Params { ISurface surface; float4 after; };
   ParameterBlock<Params> gParams;
   [shader("fragment")] float4 plainFs() : SV_Target { return gParams.surface.shade() * gParams.after; }
   [shader("fragment")] float4 constructsFs(float4 p : SV_Position) : SV_Target
   {
       ISurface s = gParams.surface;
       if (p.x > 0.5) { Huge h; h.m = float4x4(p, p, p, p); h.n = h.m; s = h; }
       return s.shade() * gParams.after;
   }
   [shader("vertex")] float4 untouchedVs(float3 p : POSITION) : SV_Position { return float4(p, 1.0); }
   [shader("fragment")] float4 onlyAfterFs() : SV_Target { return gParams.after; }
   ```

   Precondition through `TryGetModule`: member 1 of `Params_std140` is at 32 in
   `plainFs` and 144 in `constructsFs`. `Spirv` throws for `plainFs`,
   `constructsFs` and `onlyAfterFs` (message contains `after`); `untouchedVs`
   emits. With `[anyValueSize(128)]` on `ISurface` all four emit.

6. `Spirv_AnEntryPointThatCannotGenerate_LeavesTheOthersUsable`: conform
   `Glossy`:

   ```slang
   interface ISurface { float4 shade(); };
   struct Glossy : ISurface { Texture2D t; float4 shade() { return t.Load(int3(0)); } };
   ParameterBlock<ISurface> gSurface;
   [shader("vertex")] float4 vertexMain(float3 p : POSITION) : SV_Position { return float4(p, 1.0); }
   [shader("fragment")] float4 fragmentMain() : SV_Target { return gSurface.shade(); }
   ```

   `Spirv(0)` returns; `Spirv(1)` throws; the span from the first call still
   equals a second `Spirv(0)`.

### 18c. `SlangEntryPointScopeTests.cs` (new): step 14

1. `Reflection_EntryPointBindings_MatchTheEmittedSpirv`, theory at `None` and
   `Default`; rows 2 and 5 also with `PerEntryPointUsage`. For every entry point,
   every decorated `(set, binding)` is in reflection, with the name equal to the
   last dot-separated part of its `OpName`, and with the same `VkDescriptorType`
   (`MapBindingType` of the reflected type against `MapBindingType` of what
   `SlangDescriptorHeap.Collect` reads for that set). Assert the listed positions
   in the SPIR-V too (the precondition that pins Slang's slot offset).

   | Source | Expected (set, binding) |
   |---|---|
   | `Texture2D gTex; SamplerState gSamp; struct B { float4 v; Texture2D t; }; ParameterBlock<B> gB;` `FS, uniform Texture2D tex)` | `tex` (0,2); `gB` (1,0); `t` (1,1) |
   | `Texture2D g0; Texture2D g1; Texture2D g2; SamplerState gSamp; struct M { float4 v; Texture2D t; Texture2D t2; };` `FS, uniform Texture2D a, uniform ParameterBlock<M> block)` | `a` (0,4); `block` (1,0); `t` (1,5); `t2` (1,6) |
   | `Texture2D g0; Texture2D g1; SamplerState gSamp; struct In { float4 v; Texture2D t; }; struct Out { float4 w; ParameterBlock<In> inner; Texture2D u; };` `FS, uniform Texture2D a, uniform ParameterBlock<Out> block)` | `a` (0,3); `block` (1,0); `u` (1,4); `inner` (2,0); `t` (2,4) |
   | `struct Extra { float4 v; float t; }; Texture2D g0; Texture2D g1; SamplerState gSamp;` `FS, [[vk::binding(1, 3)]] uniform ConstantBuffer<Extra> cb, uniform Texture2D other)` | `cb` (3,1); `other` (0,3) |
   | `Texture2D g0; Texture2D g1;` `VS, [[vk::binding(0, 1)]] uniform Texture2D a)` loading `a`, `g0`; `FS, uniform Texture2D b)` loading `b`, `g1` | `a` (1,0) `Vertex`; `b` (0,2) `Fragment` |
   | `Texture2D g0; Texture2D g1; SamplerState gSamp; RWStructuredBuffer<float4> gOut;` compute entry with `uniform StructuredBuffer<float4> a, uniform float k, uniform RWTexture2D<float4> t` | `a` (0,4); `t` (0,5); push size 4 |

   Every declared resource is used by the body (a resource that is not read does
   not appear in the module). These positions were read from `v2026.22` modules.

2. `Reflection_EntryPointData_IsOnePushRange`: `FS, uniform float a, uniform float4 b, uniform float2 c, uniform int d)`:
   one range, offset 0, size 48, `Fragment`; members at 0, 16, 32, 40, equal to the
   push block's `OpMemberDecorate`.
3. `Reflection_MoreThanOnePushBlock_RefusesThePushMembers`, theory: data in both a
   vertex and a fragment entry (`VS, uniform float4 offset)`,
   `FS, uniform float2 scale, uniform float4 tint)`); the same name in both; a
   global `[[vk::push_constant]]` block used by the vertex stage plus fragment
   data. Both push members throw; reflection still answers (these programs have
   no descriptor set) and `Spirv(0)` returns.
4. `Reflection_InterfaceInAnEntryPushBlock`, with
   `[anyValueSize(48)] interface ISurface` and a one-`float` implementation:
   `uniform ISurface s, uniform float3 b, uniform float c` reports size 80;
   `uniform float a, uniform ISurface s, uniform float b` throws from both push
   members; with `[anyValueSize(16)]`, `uniform ISurface s, uniform int n` is
   reported with size 36. For the two reported rows every top-level member offset
   equals the `EntryPointParams_std430` offsets.

### 18d. `SlangBindlessHeapTests.cs` (new): steps 15 and 16

Compute fixtures share:
`struct Extra { float4 v; }; struct Handles { <fields> }; ParameterBlock<Handles> gH; RWStructuredBuffer<float4> gOut; [shader("compute")] [numthreads(1,1,1)] void computeMain(uint3 id : SV_DispatchThreadID) { <body> }`

| Fields | Body | Expected `(slot, type)` |
|---|---|---|
| `Texture2D.Handle tex; SamplerState.Handle samp;` | `gOut[0] += gH.tex.SampleLevel(gH.samp, float2(0.5), 0);` | (0, `SAMPLER`), (2, `TEXTURE`) |
| `Sampler2D.Handle comb;` | `gOut[0] += gH.comb.SampleLevel(float2(0.5), 0);` | (1, `COMBINED_TEXTURE_SAMPLER`) |
| `RWTexture2D<float4>.Handle rw;` | `gOut[0] += gH.rw[id.xy];` | (2, `MUTABLE_TETURE`) |
| `StructuredBuffer<float4>.Handle sb;` | `gOut[0] += gH.sb[id.x];` | (2, `RAW_BUFFER`) |
| `ConstantBuffer<Extra>.Handle cb;` | `gOut[0] += gH.cb.v;` | (2, `CONSTANT_BUFFER`) |
| `Buffer<float4>.Handle tb;` | `gOut[0] += gH.tb[id.x];` | (2, `TYPED_BUFFER`) |
| `RWBuffer<float4>.Handle rtb;` | `gOut[0] += gH.rtb[id.x];` | (2, `MUTABLE_TYPED_BUFFER`) |

1. `BindlessHeap_SingleKind_ReportsSlotAndType`, theory over the table, at
   `None` and `Default`:
   `Set == 2`, exactly those entries, `Stages == Compute`; every `(set, binding)`
   from `SpirvDecorations.ReadDescriptorBindings` is in reflection or in the heap,
   and every heap slot is in the SPIR-V; `MapBindings(heap, _ => 16)` yields one
   `DescriptorBinding` per entry with count 16 and the matching
   `VkDescriptorType`; a zero capacity throws `ArgumentOutOfRangeException`.
2. `BindlessHeap_MixedTypesOnOneBinding_IsReportedAndRefusedByTheMapper`: fields
   of rows 1 and 4 together: entries (0, `SAMPLER`), (2, `TEXTURE`),
   (2, `RAW_BUFFER`); `MapBindings` throws, the message contains
   `VK_EXT_mutable_descriptor_type`, and `capacity` was never called.
3. `BindlessHeap_WithoutHeapDescriptors_ReturnsFalse`, theory: no handle
   (`float4 x;`, body `gOut[0] = gH.x;`); a handle declared and never read
   (`Texture2D.Handle tex; float4 x;`, same body);
   `RaytracingAccelerationStructure.Handle as_;` traced with a `RayQuery`; the mixed
   program of case 2 in a session with
   `Capabilities = [Utf8Name.FromLiteral("spvDescriptorHeapEXT"u8)]`.
4. `BindlessHeap_SetFollowsTheDeclaredSets`, theory, fragment fixtures with
   `Texture2D.Handle` + `SamplerState.Handle`:
   - in a `[[vk::push_constant]] ConstantBuffer<Push>`: `Set == 0`,
     `SetLayoutSlotCount == 0`;
   - in `ParameterBlock<Handles> gH;` plus `[[vk::binding(2, 5)]] Texture2D gX;`
     (read): `Set == 1`, `SetLayoutSlotCount == 6`;
   - in `gH` plus two further `ParameterBlock`s, one unread: `Set == 3`,
     `SetLayoutSlotCount == 3`.
5. `BindlessHeap_StagesComeFromTheModulesThatDeclareIt`: a vertex and a fragment
   entry point, only the fragment sampling: `Stages == Fragment` on every entry,
   in both attribution modes.
6. `BindlessHeap_HandleBuiltFromBits_IsReported`: `uniform uint2 gBits;`,
   `uniform uint2 gSampBits;`, `DescriptorHandle<Texture2D>(gBits)` sampled with
   `DescriptorHandle<SamplerState>(gSampBits)`: returns `true`.
7. `BindlessHeap_WhenCodegenFails_Throws`: `InterfaceSurfaceModule` with no
   conformance: `TryGetBindlessHeap` throws `SlangCompilationException` twice;
   `DescriptorSetCount` is above zero.
8. `BindlessHeap_HandlesBehindAnAnnotatedInterface`: fragment module
   `[anyValueSize(32)] interface ISurface { float4 shade(float3 normal, float2 uv); };`
   `struct Handled : ISurface { float4 tint; Texture2D.Handle albedo; SamplerState.Handle samp; ... }`
   whose `shade` returns `tint * albedo.Sample(samp, uv) * float4(normal, 1.0)`,
   `ParameterBlock<ISurface> gSurface;`, entry point taking
   `float3 normal : NORMAL, float2 uv : TEXCOORD0`, conforming `Handled`.
   `TryGetBufferLayout(SetIndex(0), 0)` returns size 48; the heap entries are (0, `SAMPLER`) and
   (2, `TEXTURE`), `Stages == Fragment`; `Spirv(0)` returns a module.
9. `BindlessHeap_BesideEntryPointResources_UsesAFreeSet`:
   `struct M { float4 v; Texture2D t; }; SamplerState gSamp;` and a fragment entry
   taking `float2 uv : TEXCOORD0, uniform ParameterBlock<M> a, uniform ParameterBlock<M> b, uniform Texture2D plain, uniform Texture2D.Handle h, uniform SamplerState.Handle s`,
   using `h`, `s`, `a.t`, `b.v`, `plain`: the heap is at set 3, reflected sets are
   0, 1, 2.
10. `BindlessHeap_IsAnsweredWhenStagesAreRefused`: the 18b.5 source with
    `struct Handles { Texture2D.Handle t; SamplerState.Handle s; }; ParameterBlock<Handles> gH;`
    declared first and `onlyAfterFs` returning
    `gParams.after + gH.t.Sample(gH.s, float2(0.5))`, conforming `Small`:
    two heap bindings, `Fragment`; `Spirv(0)` throws.
11. `DescriptorHeap_UnitCases`, over hand-built words:
   a decorated sampler in the requested set is collected; the same variable in
   another set is not; an image with `Sampled` 0 throws; a truncated module
   collects nothing and does not throw.

## 19. Package docs

> **Replaced by 19R. Do not follow this step.**

`src/Ahjo.Vulkan.Slang/README.md`:

- Replace step 9's paragraph with `### Interface values in buffers` under
  "Reflection-driven layouts": the five conditions (push blocks: the first four),
  why, `E41019`, a handle costs 8 bytes of `N`; and that `Spirv` refuses entry
  points that were generated with different layouts, while two separately linked
  programs are not compared.
- `### Descriptor handles (the bindless heap)`: call `TryGetBindlessHeap`; the
  set-layout loop with `max(SetLayoutSlotCount, heap.Set + 1)` and
  `MapBindings(heap, capacity)`; bindings 0 / 1 / 2; the mixed-type refusal and
  that Slang's default assumes mutable descriptors; it compiles every entry point;
  required device features; acceleration-structure handles are device addresses.
- `### Entry-point uniform parameters`: reported, in graphics and compute stages;
  their stage is their entry point's; one push block per program, otherwise the
  push members throw.
- `### Generated modules this package refuses`: the D1 cast, the D11 copy, the
  D10 disagreement (the first `Spirv` call generates every entry point, so a
  crash or hang in one reaches a call for another); **these are three checks, not
  validation**, with the E20 shapes listed as known to pass through, and
  `SLANG_RUN_SPIRV_VALIDATION=1` as the debugging aid.
- "Stage flags: two modes, and one of them compiles": add that
  `TryGetBindlessHeap` and the first `Spirv` call also compile every entry point,
  and that push-constant stages are the entry point's stage for an entry block.
  Update "Two things reflection refuses rather than guesses" for steps 13 and 14.
- "Resource-carrying implementations": add handles to the alternatives; add that
  an implementation holding resources, reached through a field of an
  `RWStructuredBuffer`, produces invalid output that is not detected (E20.4).
- "What this package does not do yet": match.

`src/Ahjo.Vulkan.Slang/CLAUDE.md`:

- Rename `## Reflection — eleven rules ...` to `fourteen rules`; append, before
  "Two further constraints": **12** interface value layouts (E11, the clauses,
  "do not relax one without re-measuring", the count call returning 0);
  **13** the heap is read from the module (why not the index, the usage metadata or
  `isParameterLocationUsed`; why default reflection does not compile for it, D8);
  **14** entry-point scopes (E18: offsets, the slot offset inside blocks, the
  correction, the varying ranges, one push block).
- The closing "Stage attribution is opt-in ..." paragraph: push-constant stages
  are the program union for a global block and the entry point's stage for an
  entry block.
- "Resource-carrying implementations": replace the two bullets with pointers to
  rules 12 and 13; add the generation pass, the three checks and their order, and
  E20.
- "Boundaries", the zero-argument `abort()` bullet: the first `Spirv` call for any
  entry point reaches it.
- Search non-generated docs and test comments for "eleven" counting these rules.

`python tools/sync-codex.py`, then `--check`. No benchmark change.

## 20. Upstream notes (nothing is filed)

- New `docs/upstream/slang-rwstructuredbuffer-interface-copy.slang`: the compute
  source of test 18b.2.
- New `docs/upstream/slang-rwstructuredbuffer-interface-copy.md`, in the shape of
  the existing reports. Command:
  `slangc slang-rwstructuredbuffer-interface-copy.slang -target spirv -profile spirv_1_5 -entry computeMain -stage compute -conformance "Plain:IShade=0" -o out.spv`
  then `spirv-val --target-env vulkan1.2 out.spv`. Results on `v2026.22`, 3 runs
  at `-O0` and `-O1`, win-x64 and linux-x64 with identical hashes: exit 0,
  invalid (`Result Type does not logically match the Operand type`); with
  `StructuredBuffer<Item>`, valid. Removal condition: a pinned Slang emits a valid
  module for it; then delete `SlangMismatchedCopy`, its call and its tests.
- `docs/upstream/README.md`: a table row.
- `docs/upstream/slang-singleton-conformance-opaque-bitcast.md`, "When to remove
  the guard": name the **whole**
  `Spirv_UnreadResourceFields_AreRefusedOnlyWhenTheCastSurvives` test, not its
  unoptimized half (expected from Slang diagnosing by type, not measured).
- Run the new repro once with the staged `slangc` and confirm both results.

## 21. Verify

> **Replaced by 21R. Do not follow this step.**

1. `dotnet test --project tests/Ahjo.Vulkan.Slang.Tests/Ahjo.Vulkan.Slang.Tests.csproj -c Release`
   — all pass, zero warnings, `AHJO_VULKAN_TIER` unset, no `--filter` on the final
   run. The prototype ran 323 tests; treat the number as a reference.
2. `dotnet test --project tests/Ahjo.Vulkan.Slang.Native.Tests/Ahjo.Vulkan.Slang.Native.Tests.csproj -c Release`
   (driverless; the drift list of step 17). **Not run on the prototype.**
3. `python tools/sync-codex.py --check` exits 0.
4. The `grep` of step 9, repeated, prints nothing, and so does
   `grep -rnE "generates again|Nothing is cached|generated once per index" src/Ahjo.Vulkan.Slang tests/Ahjo.Vulkan.Slang.Tests --include=*.cs --include=*.md`.
5. The repro of step 20 gives both stated results.
6. **Stop and report**, changing nothing in a rule or predicate, if: an 18a case 1
   or 18c position assertion fails; an existing test hits a new refusal; step 14's
   "not a push-constant block" exception appears; or a test run crashes or hangs.

PR description (`Closes #255`):

- behaviour changes: `SlangProgram.Spirv` throws where it returned an invalid
  module (two shapes) and where entry points disagree on a block layout; its first
  call generates every entry point, so it costs more and a compiler crash or hang
  in one entry point reaches a call for another; `TryGetBufferLayout` and the push
  members throw where they cannot report; entry-point uniforms now appear in
  reflection, so `SetLayoutSlotCount` can grow; and `PushConstantRanges` throws
  for a program with more than one push block (a global one plus entry-point data,
  or data on two entry points), where it used to report the global block or
  nothing;
- new API: `SlangReflection.TryGetBindlessHeap`, `SlangBindlessHeap`,
  `SlangBindlessBinding`, `SlangVulkanMapping.MapBindings(SlangBindlessHeap, ...)`;
- not covered: the spec's E20 shapes, and separately linked programs that disagree
  on a layout. Full SPIR-V validation is revisited in a follow-up issue, starting
  with the `ParameterBlock` copy case; the coordinating session files it. Name it
  by number only once it exists;
- downstream, aggregate facts only (spec E10, E21): two of the Ahjo engine's tests
  assert a non-empty result for a program step 2 now refuses and will throw (by
  code reading, not run); none of its production shaders uses an interface-typed
  block or global; the guard's predicate matched none of the 197 modules built
  from its shaders (reported by the requesting session, not re-run); it has none
  of the shapes steps 11, 13 and 14 refuse; outside tests it reads no Slang
  reflection and calls `Spirv` at 3 sites.

The Ahjo repository is private and this one is public: keep to aggregate facts. No
commit hashes, and no file, type or test names from it, in the PR or in any
committed file.

---

# Revision: stage comparison redesigned (apply on top of the WIP commit)

> **This revision awaits the human's sign-off.** Start only once it is approved.
> Design: spec E23, E24, D9, D10.

Steps 9 to 18 and 20 are implemented (the local WIP commits on this branch).
These amendments change that code. Apply them in order: 11R, 12R, 14R, 18R, 19R,
21R. Steps 19 and 21 were held and are replaced whole. The verification limit at
the top applies.

| Amendment | Replaces | Code change |
|---|---|---|
| 11R | the matching rule and the message of step 11 | the message; tests |
| 12R | step 12's key, what is read, and when the comparison runs; its message stays | yes |
| 14R | step 14's reading of the scope's two offsets | yes |
| 18R | nothing; adds to step 18 | tests |
| 19R | step 19 | docs |
| 21R | step 21 | verification, PR description |

Resolved, no change needed: the implementation has no `InternalsVisibleTo` for a
probe and no placeholder exception text; both mapper methods keep their own doc
comments; `ApplyStages` does not query metadata for fixed-stage bindings; the
entry push range is built only when there is exactly one block.

## 11R. Copy check: matching rule and message

The rule, which `SlangMismatchedCopy` already implements: report an
`OpCopyLogical` whose result type is not a struct or array, or whose operand type
is recorded and is the same id or does not logically match. Two **different** type
ids logically match only if both are arrays of equal constant length, or both
structs with the same member count, and each element or member pair is the same id
or logically matches. Any other pair of different ids does not match ("same
opcode" in step 11 was wrong).

`tests/Ahjo.Vulkan.Slang.Tests/SlangGenerationTests.cs`: in `Module(...)`, after
`Add(30, 8, 7);`, add `Add(21, 20, 32, 1);` (a signed int) and
`Add(30, 21, 20);`. Add the `MismatchedCopy_UnitCases` row
`("memberSignedness", true)` with
`Module([OpLoad, 21, 10, 90], [OpCopyLogical, 8, 11, 10])`.

The check also refuses a second family, correctly (spec E16): an interface value
in a struct nested inside a constant buffer or parameter block. The message names
only the first cause, so in `SlangProgram.cs` replace its sentence "The known
cause is ... a read/write buffer of the interface type itself." with:

```
The known causes involve an interface-typed value in a buffer: reading such a field from an element of an RWStructuredBuffer or RasterizerOrderedStructuredBuffer (use a StructuredBuffer, or a read/write buffer of the interface type itself), and such a field in a struct nested inside a constant buffer or parameter block (declare the field directly in the block's element type, or read it from a StructuredBuffer).
```

Do not change the predicate. Add two theories to `SlangGenerationTests.cs`
(fixtures in `ShaderFixtures.cs`), both at `None` and `Default`, conforming
`Small`. `N(types, decl, surface)` = `Iface` and `P` of 18R, `types`, `decl`, then

```slang
[shader("fragment")] float4 fragmentMain(float4 p : SV_Position) : SV_Target
{ ISurface s = SURFACE; if (p.x > 0.5) { Huge h; h.m = float4x4(p, p, p, p); h.n = h.m; s = h; } return s.shade(); }
```

- `Spirv_AnInterfaceInANestedStructOfABlock_IsRefused`:
  `N(struct Outer { Params p; float4 tail; };, DECL, gO.p.surface)` with `DECL` =
  `ConstantBuffer<Outer> gO;` and `ParameterBlock<Outer> gO;`, each plain and
  with `[anyValueSize(128)] ` prefixed to the source. `Spirv(0)` throws; the
  message contains `OpCopyLogical` and
  `nested inside a constant buffer or parameter block`.
- `Spirv_TheAlternativesTheMessageNames_Emit`:
  `N(, ConstantBuffer<Params> gO;, gO.surface)` and
  `N(struct Outer { float4 head; Params p; };, StructuredBuffer<Outer> gO;, gO[0].p.surface)`.
  `Spirv(0)` returns.

## 12R. Compare only the slots that can disagree

`src/Ahjo.Vulkan.Slang/SlangBufferLayout.cs`: add, documented,
`internal bool HoldsInterface { get; init; }`.

`src/Ahjo.Vulkan.Slang/SlangReflection.cs`:

- `BuildBufferLayout`: keep `CheckInterfaces`' result in a local, use it for the
  clause 5 condition, and set `HoldsInterface` on both returned layouts.
- Write the walk sequence once. New
  `private static List<EntryPushBlock> WalkScopes(SlangProgramLayout* layout, SlangEntryPointInfo[] entryPoints, WalkState state, out int globalPushRangeCount)`:
  the constructor's `Walk` over `UnwrapGlobalScope(...)` with its comment, then
  `globalPushRangeCount = state.PushConstantRangeCount` (**after the global walk
  and before the entry-point scopes**), then `WalkEntryPointScopes`, then
  `AddBufferLayoutsFromBindingRangeFacts`; return the entry push blocks. The
  constructor calls it, then passes `globalPushRangeCount` to
  `BuildPushConstantRanges`, and no longer makes the facts call itself. (A program
  with two global push blocks is now refused after the walk, not in the middle of
  it.)
- New `internal static HashSet<(uint Set, uint Slot)> ReadInterfaceSlots(SlangProgram program)`:
  1. take the layout from `program.LinkedComponent` and the entry points from
     `program.EntryPoint(i)`;
  2. call `WalkScopes` with a new `WalkState`, ignoring both results. Do **not**
     build push-constant ranges, apply stages or group;
  3. return every `(set, slot)` in `state.BufferLayouts` whose layout
     `HoldsInterface` and at which `state.Pending` has **exactly one** entry.

`src/Ahjo.Vulkan.Slang/Internal/SlangBlockLayout.cs`:

```csharp
internal static Dictionary<(uint Set, uint Binding), (string Variable, Dictionary<string, (uint Offset, uint ArrayStride)> Members)> Read(
    ReadOnlySpan<uint> words, IReadOnlySet<(uint Set, uint Binding)> slots);
```

- Read only `Uniform` / `StorageBuffer` variables whose `(set, binding)` is in
  `slots`. **A slot with more than one such variable is left out of the result**,
  whatever order the variables come in. `OpName` is kept for the message only.
- `FirstDifference` takes two of these, visits the first one's slots in ascending
  `(set, binding)` order, and returns the same tuple as today.
- Update the type's and both members' XML docs: the comparison is over the given
  slots and no longer keyed by name.

`src/Ahjo.Vulkan.Slang/SlangProgram.cs`, `FindLayoutConflicts`:

1. fewer than two entry points with a module: return with nothing refused;
2. `ReadInterfaceSlots(this)` inside `catch (NotSupportedException)`; on the
   exception return with nothing refused, with a comment that a program the scope
   walk cannot describe is not compared;
3. no slots: return with nothing refused;
4. read every module with those slots; the pair loop and the message are
   unchanged.

XML docs of `Spirv`, third bullet, becomes: "two entry points whose modules lay
out differently a block that holds an interface value, at a slot where the program
declares exactly one thing. Every entry point in such a pair is refused, with
empty `Diagnostics`; the others are still handed out. Not compared: blocks reached
through a descriptor handle, slots two declarations share, blocks holding no
interface value, programs whose layout the scope walk cannot describe, and
separately linked programs."

Do not widen the key, match by name, or add the descriptor heap: each was measured
(spec E23) or has no declaration to match on.

## 14R. Sentinel check on the entry scope's offsets

In `WalkEntryPointScopes`, read both offsets of the scope as `nuint`. If either is
greater than `uint.MaxValue`, throw `NotSupportedException`, then cast:

```
Entry point '{name}' reports a descriptor binding offset of {slot} and a space offset of {space} for its uniform parameters; one of these is Slang's sentinel for a value that depends on unresolved generic parameters or link-time constants. Reflect a fully specialized program.
```

No fixture produces a sentinel here; add no test.

## 18R. Tests

All existing tests stay as they are and pass, including
`Spirv_StagesWithDifferentLayouts_AreRefused` and
`BindlessHeap_IsAnsweredWhenStagesAreRefused`.

New `tests/Ahjo.Vulkan.Slang.Tests/SlangStageComparisonTests.cs` (fixtures may
live in it or in `ShaderFixtures.cs`). Programs that conform something conform
`Small` to `ISurface`. In the sources:

- `AB` = `struct A { float4 v; }; struct B { float2 a; float2 b; float4 v; };`
- `Two(decls, x, y)` = `AB`, `decls`, `RWStructuredBuffer<float4> gOut;`, then two
  compute entry points `first` and `second`
  (`[numthreads(1,1,1)] void first(uint3 id : SV_DispatchThreadID)`) whose bodies
  are `gOut[id.x] = x;` and `gOut[id.x] = y;`
- `H(a, b, x, y)` = `Two` with
  `struct HA { a h; }; struct HB { b h; }; ParameterBlock<HA> gA; ParameterBlock<HB> gB;`
- `Iface` =
  `interface ISurface { float4 shade(); }; struct Small : ISurface { float a; float4 shade() { return float4(a); } }; struct Huge : ISurface { float4x4 m; float4x4 n; float4 shade() { return mul(m, n[0]); } };`
- `P` = `struct Params { ISurface surface; float4 after; };`

### 18R.1 `Spirv_ModulesThatLegitimatelyDifferAtASlot_AreHandedOut(string which, bool differ)`

At `None` and `Default`, every entry point returns a module. Where `differ` is
`true`, also assert as a precondition that
`SlangBlockLayout.FirstDifference(Read(program.Spirv(0), every), Read(program.Spirv(1), every))`
is not null, with `every` = sets 0 to 7 by bindings 0 to 7.

| `which` | `differ` | Source |
|---|---|---|
| `heapStructured` | true | `H(StructuredBuffer<A>.Handle, StructuredBuffer<B>.Handle, gA.h[id.x].v, gB.h[id.x].v)` |
| `heapConstant` | true | `H(ConstantBuffer<A>.Handle, ConstantBuffer<B>.Handle, gA.h.v, gB.h.v)` |
| `heapMixedClass` | false | `H(ConstantBuffer<A>.Handle, StructuredBuffer<B>.Handle, gA.h.v, gB.h[id.x].v)` |
| `heapBothInEach` | false | `heapStructured`'s handles; `gA.h[id.x].v + gB.h[id.x].v`, `gB.h[id.x].v + gA.h[id.x].v` |
| `heapBothInEachSwapped` | false | the same with `ParameterBlock<HB> gB;` declared first and the two expressions exchanged |
| `heapStages` | true | `struct Handles { StructuredBuffer<float4x4>.Handle transforms; StructuredBuffer<float4>.Handle colors; }; ParameterBlock<Handles> gH;` vertex `vertexMain(float3 p : POSITION) : SV_Position` returning `mul(gH.transforms[0], float4(p, 1.0))`; fragment `fragmentMain() : SV_Target` returning `gH.colors[0]` |
| `rawBytes` | true | `Two(ByteAddressBuffer gBytes;, gBytes.Load<float4>(0), float4(gBytes.Load<uint>(0)))` |
| `aliasedBlocks` | true | `Two([[vk::binding(0, 1)]] ConstantBuffer<A> gA; [[vk::binding(0, 1)]] ConstantBuffer<B> gB;, gA.v, gB.v)` |
| `aliasedBlocksBothInEach` | false | the same declarations; `gA.v + gB.v`, `gB.v + gA.v` |
| `aliasedBlocksBothInEachSwapped` | false | `gB` declared first; `gB.v + gA.v`, `gA.v + gB.v` |
| `entryParameters` | true | `AB`, `RWStructuredBuffer<float4> gOut;`, `first` and `second` each taking `uint3 id : SV_DispatchThreadID, [[vk::binding(0, 1)]] uniform ConstantBuffer<A> cb` (`B` in `second`), body `gOut[id.x] = cb.v;` |
| `entryParametersWithInterfaces` | true | `Iface`, `struct P1 { ISurface s; float4 after; }; struct P2 { float4 lead; ISurface s; float4 after; }; RWStructuredBuffer<float4> gOut;`, the same two entry points with `ConstantBuffer<P1>` / `<P2>`, bodies `gOut[id.x] = cb.s.shade() * cb.after;` and `gOut[id.x] = cb.s.shade() * cb.after * cb.lead;` |

### 18R.2 `Spirv_OneDeclarationGeneratedTwoWays_IsRefused(string which)`

`D(types, decl, surface, after)` = `Iface`, `types`, `decl`, then

```slang
[shader("fragment")] float4 plainFs(float4 p : SV_Position) : SV_Target { return SURFACE.shade() * AFTER; }
[shader("fragment")] float4 constructsFs(float4 p : SV_Position) : SV_Target
{ ISurface s = SURFACE; if (p.x > 0.5) { Huge h; h.m = float4x4(p, p, p, p); h.n = h.m; s = h; } return s.shade() * AFTER; }
[shader("vertex")] float4 untouchedVs(float3 q : POSITION) : SV_Position { return float4(q, 1.0); }
```

At `None` and `Default`: `Spirv(0)` throws with `different layouts for one block`,
`Spirv(1)` throws, `Spirv(2)` returns.

| `which` | `types` | `decl` | `surface` | `after` |
|---|---|---|---|---|
| `parameterBlock` | `P` | `ParameterBlock<Params> gP;` | `gP.surface` | `gP.after` |
| `constantBuffer` | `P` | `ConstantBuffer<Params> gP;` | `gP.surface` | `gP.after` |
| `looseGlobal` | `P` | `uniform Params gP;` | `gP.surface` | `gP.after` |
| `structured` | `P` | `StructuredBuffer<Params> gP;` | `gP[uint(p.x)].surface` | `gP[uint(p.x)].after` |
| `structuredOfInterface` | | `StructuredBuffer<ISurface> gS;` | `gS[uint(p.x)]` | `float4(1)` |
| `readWriteOfInterface` | | `RWStructuredBuffer<ISurface> gS;` | `gS[uint(p.x)]` | `float4(1)` |
| `constantBufferArray` | `P` | `ConstantBuffer<Params> gP[2];` | `gP[1].surface` | `gP[1].after` |
| `structuredArray` | `P` | `StructuredBuffer<Params> gP[2];` | `gP[1][0].surface` | `gP[1][0].after` |
| `nestedBlock` | `P` + `struct Outer { float4 w; ParameterBlock<Params> inner; };` | `ParameterBlock<Outer> gO;` | `gO.inner.surface` | `gO.inner.after * gO.w` |
| `arrayMember` | `struct Many { ISurface surfaces[2]; float4 after; };` | `ParameterBlock<Many> gP;` | `gP.surfaces[1]` | `gP.after` |
| `generic` | `struct Wrap<T> { T value; float4 after; };` | `ConstantBuffer<Wrap<ISurface>> gP;` | `gP.value` | `gP.after` |
| `explicitSpace` | `P` | `[[vk::binding(0, 3)]] ConstantBuffer<Params> gP;` | `gP.surface` | `gP.after` |
| `blockWithTexture` | `struct Tex { Texture2D t; ISurface surface; float4 after; };` | `ParameterBlock<Tex> gP;` | `gP.surface` | `gP.after * gP.t.Load(int3(0))` |
| `besideHandles` | `P` + `struct H { StructuredBuffer<float4>.Handle a; StructuredBuffer<float2>.Handle b; };` | `ParameterBlock<Params> gP; ParameterBlock<H> gH;` | `gP.surface` | `gP.after * gH.a[0] * gH.b[0].x` |
| `twoPushBlocks` | `P` + `struct Push { float4 v; };` | `ParameterBlock<Params> gP; [[vk::push_constant]] ConstantBuffer<Push> a; [[vk::push_constant]] ConstantBuffer<Push> b;` | `gP.surface` | `gP.after * a.v`; and `untouchedVs` returns `float4(q, 1.0) + b.v` |

### 18R.3 `Spirv_ADisagreementThatIsNotCompared_IsHandedOut(string which)`

Known gaps, pinned. Default session; all three entry points return.

| `which` | `types` | `decl` | `surface` | `after` |
|---|---|---|---|---|
| `throughHandle` | `P` + `struct H { ConstantBuffer<Params>.Handle h; };` | `ParameterBlock<H> gH;` | `gH.h.surface` | `gH.h.after` |
| `sharedSlot` | `P` | `[[vk::binding(0, 1)]] ConstantBuffer<Params> gP; [[vk::binding(0, 1)]] ConstantBuffer<Params> gQ;` | `gP.surface` | `gP.after` |

### 18R.4 `BlockLayout_ASlotWithTwoVariables_IsLeftOutWhateverTheOrder(uint[] order, int blocks)`

Rows `([10], 1)`, `([10, 11], 0)`, `([11, 10], 0)`. Hand-built words:
`OpMemberDecorate` struct 2 member 0 `Offset` 0 and struct 3 member 0 `Offset`
16; for each id in `order`, `DescriptorSet` 0 and `Binding` 0; `OpTypeFloat` 1;
structs 2 and 3 of one float; `OpTypePointer` 4 and 5 (`Uniform`) to them; for
each id in `order`, an `OpVariable` of storage `Uniform`, pointer 4 for id 10 and
5 for id 11. `Read(words, {(0, 0)})` has `blocks` entries; `Read(words, {})` has
none.

## 19R. Package docs

Line numbers are those of the WIP commit. Two headings are cited by exception
messages and must read exactly `### Interface values in buffers` and
`### Generated modules this package refuses`.

`src/Ahjo.Vulkan.Slang/README.md`:

1. "Resource-carrying implementations" (line 212): replace the paragraph and
   snippet starting "**Block size: declare `[anyValueSize(N)]`.**" (lines 290 to
   310) with one sentence linking to "Interface values in buffers". Add descriptor
   handles to the alternatives (a handle costs 8 bytes of `N`), and state that a
   resource-carrying implementation reached through a field of an
   `RWStructuredBuffer` produces invalid output that is not detected (spec
   E20.4).
2. After "What is inside a buffer" (line 619), add
   `### Interface values in buffers`: the conditions under which
   `TryGetBufferLayout` and the push members answer (spec E12; push blocks the
   first four), why, the `NotSupportedException`, and `E41019`. Say that on
   `v2026.22` an interface value in a struct nested inside a constant buffer or
   parameter block does not work, with or without the attribute (`E99997`, or the
   copy refusal), and that a field declared directly in the element type, or a
   `StructuredBuffer`, does (spec E16).
3. Add `### Generated modules this package refuses`, three checks, **not
   validation**:
   - the opaque `OpBitcast` and the mismatched `OpCopyLogical`, with their causes
     (both families for the copy) and alternatives;
   - entry points that disagree on the layout of a block holding an interface
     value, at a slot the program declares once. List what is not compared: blocks
     reached through descriptor handles, shared slots, blocks without interface
     values, programs the layout walk cannot describe, extent-only differences and
     separately linked programs;
   - the first `Spirv` call generates every entry point, so a compiler crash or
     hang in one reaches a call for another;
   - the spec E20 shapes that pass through, and
     `SLANG_RUN_SPIRV_VALIDATION=1` as the debugging aid.
4. Add `### Descriptor handles (the bindless heap)`: `TryGetBindlessHeap`; the
   set-layout loop with `max(SetLayoutSlotCount, heap.Set + 1)` and
   `MapBindings(heap, capacity)`; bindings 0 / 1 / 2; the mixed-type refusal and
   that Slang's default assumes mutable descriptors; it generates every entry
   point and throws if one cannot; required device features;
   acceleration-structure handles are device addresses.
5. Add `### Entry-point uniform parameters`: reported, in graphics and compute
   stages; their stage is their entry point's; one push block per program.
6. The sample under "Reflection-driven layouts" (lines 316 to 334): after it, say
   that `PushConstantRanges` throws for a program with more than one push block or
   an unreportable push layout, and that the heap is not among the sets.
7. "Stage flags" (lines 774 to 799): the table's "none; cannot throw" becomes
   "none; generates no code" (the accessors named in item 9 can still throw
   `NotSupportedException`). Say that `TryGetBindlessHeap` and the first `Spirv`
   also generate every entry point. Replace the paragraph "**Push-constant ranges
   keep the union in both modes.**": a global block has the program union in both
   modes; an entry block has its entry point's stage; entry-point bindings have
   their entry point's stage in both modes.
8. "Two things reflection refuses rather than guesses" (line 831): retitle
   "What reflection refuses rather than guesses".
9. In that section: replace the push bullet (two global blocks throw when
   reflection is built; a global block plus entry data, or data on two entry
   points, throws from `PushConstantRanges` and `TryGetPushConstantLayout`); add
   bullets for an interface layout (`TryGetBufferLayout`) and an unmeasured
   entry-point scope shape; keep the matrix bullet; change "Both are cases" to
   "Each is a case".
10. "What this package does not do yet" (line 920): the resource-carrying bullet
    (lines 934 to 936) also points to "Generated modules this package refuses".

`src/Ahjo.Vulkan.Slang/CLAUDE.md`:

1. "Boundaries", the zero-argument `abort()` bullet (line 111): the crash comes
   from the first `Spirv` call for any entry point, and from
   `TryGetBindlessHeap`.
2. "The guard" bullet (line 267): the checks run in the one generation pass;
   there are three (cast, copy, stage comparison), in that order.
3. Replace the "**Block size** ... Not fixed here" bullet (line 286) and the
   "**Unreported heap** ... Not fixed here" bullet (line 293) with pointers to
   rules 12 and 13. Add a bullet for the comparable-slot rule: what it compares,
   what it does not, "do not widen the key or match by name without re-measuring"
   (spec E23: the descriptor heap and raw byte buffers legitimately differ per
   module), and the E20 shapes.
4. Rename the heading at line 298 from "eleven rules" to "fourteen rules" and
   append, before the paragraph starting "Two further constraints": **12**
   interface value layouts (spec E11, the conditions, "do not relax one without
   re-measuring", the attribute-count call returning 0); **13** the heap is read
   from the module (why not the set index, the usage metadata or
   `isParameterLocationUsed`; why default reflection does not generate code for
   it, D8); **14** entry-point scopes (E18: offsets and their sentinels, the slot
   offset inside blocks, the space correction, the varying ranges, one push
   block).
5. "Two further constraints" (line 501): correct the push statement as in README
   item 9, and count the refusals the section now has.
6. The closing paragraph (line 520): attribution is still opt-in because it
   generates code; push-constant stages are the program union for a global block
   and the entry point's stage for an entry block.
7. Search non-generated docs and test comments for "eleven" counting these rules.

Then `python tools/sync-codex.py` and `--check`. No benchmark change.

## 21R. Verify

1. `dotnet test --project tests/Ahjo.Vulkan.Slang.Tests/Ahjo.Vulkan.Slang.Tests.csproj -c Release`
   — all pass, zero warnings, `AHJO_VULKAN_TIER` unset, no `--filter` on the final
   run. The scratch copy of this revision ran 371 tests; a reference, not a
   target.
2. `dotnet test --project tests/Ahjo.Vulkan.Slang.Native.Tests/Ahjo.Vulkan.Slang.Native.Tests.csproj -c Release`
3. `python tools/sync-codex.py --check` exits 0.
4. Each prints nothing:
   - `grep -rnE "matching the emitted block|equal to what is emitted|also fixes the reflected block size" src/Ahjo.Vulkan.Slang --include=*.md`
   - `grep -rnE "generates again|Nothing is cached|generated once per index" src/Ahjo.Vulkan.Slang tests/Ahjo.Vulkan.Slang.Tests --include=*.cs --include=*.md`
   - `grep -rn "binding and variable name" src/Ahjo.Vulkan.Slang --include=*.cs --include=*.md`
   - `grep -rnE "Not fixed here|eleven rules|Push-constant ranges keep the union|stay the program union|Two things reflection refuses" src/Ahjo.Vulkan.Slang --include=*.md`
5. `grep -cE "^### (Interface values in buffers|Generated modules this package refuses)$" src/Ahjo.Vulkan.Slang/README.md`
   prints `2`.
6. The repro of step 20 gives both stated results.
7. **Stop and report**, changing nothing in a rule or predicate, if: an 18R.1
   row is refused or its precondition fails; an 18R.2 row is handed out; an 11R
   theory fails; an existing test fails; or a test run crashes or hangs.

PR description (`Closes #255`):

- behaviour changes: `SlangProgram.Spirv` throws where it returned an invalid
  module (two shapes) and where entry points disagree on the layout of a block
  holding an interface value; its first call generates every entry point, so it
  costs more and a compiler crash or hang in one entry point reaches a call for
  another; `TryGetBufferLayout` and the push members throw where they cannot
  report; entry-point uniforms now appear in reflection, so `SetLayoutSlotCount`
  can grow; and `PushConstantRanges` throws for a program with more than one push
  block (a global one plus entry-point data, or data on two entry points), where it
  used to report the global block or nothing;
- new API: `SlangReflection.TryGetBindlessHeap`, `SlangBindlessHeap`,
  `SlangBindlessBinding`, `SlangVulkanMapping.MapBindings(SlangBindlessHeap, ...)`;
- not covered: the spec's E20 shapes; a layout disagreement reached through a
  descriptor handle, on a slot two declarations share, or between separately
  linked programs. Full SPIR-V validation is revisited in a follow-up issue,
  starting with the `ParameterBlock` copy case; the coordinating session files it.
  Name it by number only once it exists;
- downstream, aggregate facts only (spec E10, E21): two of the Ahjo engine's tests
  assert a non-empty result for a program step 2 now refuses and will throw (by
  code reading, not run); none of its production shaders uses an interface-typed
  block or global; the guard's predicate matched none of the 197 modules built
  from its shaders (reported by the requesting session, not re-run); it has none
  of the shapes steps 11, 12R, 13 and 14 refuse; outside tests it reads no Slang
  reflection and calls `Spirv` at 3 sites.

The Ahjo repository is private and this one is public: keep to aggregate facts. No
commit hashes, and no file, type or test names from it, in the PR or in any
committed file.

---

# Revision 2: after the review of PR #285

> **Approved by the human on 2026-11-29.** Nothing in it is open or conditional.
> Design: spec "Revision 2", E25 to E34 and D12 to D18.

Apply on top of `1182d6a`, in order. Paths without a prefix are under
`src/Ahjo.Vulkan.Slang/`; line numbers are those of `1182d6a`. The build is
expected to be broken between steps and is checked after R10. The code and tests
of R1 to R10 were prototyped together (spec E33); write them from this text.

**Verification limit:** only `tests/Ahjo.Vulkan.Slang.Tests`,
`tests/Ahjo.Vulkan.Slang.Native.Tests` and scratch probes. No solution-wide build
or test, no `tests/Ahjo.Vulkan.Tests`, no benchmarks, no AOT publish. Only the
pinned Slang. Nothing is posted or filed upstream.

## What this supersedes

| Earlier step | Status after this revision |
|---|---|
| 2, 10 (and 10's replaced comments) | the generation pass and failure cache go (R1); `Spirv` is lazy again, and a refusal is not remembered |
| 3 | its XML docs for `Spirv` are rewritten (R11) |
| 11, 11R | predicate unchanged; the message is corrected (R7); tests are added (R10) |
| 12, 12R | **withdrawn** whole (R1) |
| 13 | unchanged, except that `HoldsInterface`, added by 12R, goes (R1) |
| 14, 14R | unchanged in behaviour; the walk that collects bindings changes (R3 to R5) |
| 15, 16 | **withdrawn** whole (R2) |
| 17 | one entry removed, one added (R9) |
| 18, 18b | the stage-comparison rows go and tests change (R10) |
| 18c | its descriptor-type oracle moves into the test project (R10) |
| 18d, 18R.1 to 18R.4 | **withdrawn** whole (R10) |
| 19R | items 3 and 4 and every statement about the heap, the third check or generating every entry point are replaced by R11; the rest stands |
| 20 | its upstream note is corrected (R12) |
| 21R | replaced by R13, including the PR description |

## R1. One entry point at a time (D14, D18)

`SlangProgram.cs`:

- Delete the fields `_failures` and `_layoutConflicts` with their comments, and
  the constructor's `_failures` line.
- Delete `GenerateAll`, `TryGetModule`, `Generate` and `FindLayoutConflicts`.
- `Spirv(int)` again generates on demand, as on `main`: `LinkedComponent`; the two
  range checks; if `_codeBlobs[index]` is null, in this order
  1. `getEntryPointCode`, then `TakeDiagnostics`;
  2. on `rc < 0 || code == null`: **first release `code` if it is not null**
     (comment: a failing call may still hand back a blob), then throw the
     `E50100` or the generic exception, texts unchanged;
  3. the size check, unchanged;
  4. the `SlangOpaqueBitcast` check, then the `SlangMismatchedCopy` check, each
     releasing the blob and **throwing directly**; comment: "Checked before the
     blob is cached: nothing is kept on refusal, so a later call generates and
     refuses again.";
  5. append the diagnostics to `_warnings`, cache the blob.

  Return the span over the cached blob. No `try` / `catch`.

Delete `Internal/SlangBlockLayout.cs`.

`SlangBufferLayout.cs`: delete `HoldsInterface` and its XML doc.

`SlangReflection.cs`: delete `ReadInterfaceSlots` with its docs; remove the
`HoldsInterface` initializers in `BuildBufferLayout` (the local
`holdsInterface` stays for clause 5). `WalkScopes` stays.

## R2. Remove the heap API (D15)

- Delete `SlangBindlessHeap.cs`, `SlangBindlessBinding.cs`,
  `Internal/SlangDescriptorHeap.cs`.
- `SlangReflection.cs`: delete the fields `_bindlessHeapRead` / `_bindlessHeap`,
  `TryGetBindlessHeap` and `ReadBindlessHeap`. Class remarks: "Everything except
  `ToJson` is computed once, eagerly, in the constructor ... That one is computed
  on demand and cached." Replace the heap paragraph of `SetLayoutSlotCount` with:
  "**A descriptor heap is not counted.** A program that uses `DescriptorHandle`
  binds one more set, which reflection does not report (#287)." In `Bindings`,
  replace the heap sentence with "The set a `DescriptorHandle` binds is not
  included (#287)."
- `SlangVulkanMapping.cs`: delete `MapBindings(this SlangBindlessHeap, ...)` with
  its docs.
- `SlangUnboundedCapacity.cs`: remarks name only the span overload again ("...
  `SlangDescriptorCountKind.Fixed`, so an implementation may assume it is only
  ever asked about bindings it must size.").

## R3. Facts travel with the declaration (D13)

`SlangReflection.cs`:

- `PendingBinding` gains `nint LeafTypeLayout`, `bool IsNamed`,
  `SlangBufferLayout? Layout`, `nint ElementType` (init-only), and
  - `With(in BindingFacts)`: sets `Name`, `ImageFormat`, `IsSpecializable` on
    the binding, `LeafTypeLayout`, and `IsNamed = true`;
  - `Unnamed()`: empty name, unknown format, not specializable, no leaf,
    `IsNamed = false`;
  - `WithLayout()`: unchanged if `Layout` is set or there is no leaf; otherwise,
    when the leaf's element exists and has a non-zero `UNIFORM` size, sets
    `Layout = BuildBufferLayout(element, Binding.Name, isPushConstant: false)`
    and `ElementType = (nint)spReflectionTypeLayout_GetType(element)`.
- `WalkState` loses `Facts` and `BufferLayouts`. Delete
  `AddBufferLayoutsFromBindingRangeFacts` and its call in `WalkScopes`.
- `CollectBindingRangeFacts(SlangReflectionTypeLayout*)` returns
  `Dictionary<(long Set, long Range), BindingFacts>` for that scope, keyed by the
  binding range's descriptor set index and first descriptor range index. It no
  longer takes the set, the corrections or the slot shift.
- New `static bool TryGetFirstRange(layout, bindingRange, type, out long set, out long range)`:
  `false` for the five skipped binding types, **for a binding range whose
  `getBindingRangeDescriptorRangeCount` is `<= 0`** (comment: it still reports
  indices, which are another declaration's), and for negative indices.
- New `static BindingFacts ReadFacts(layout, bindingRange, type)`: the four facts
  read today, `ImageFormatOf` included.
- `Walk`: step 0 takes the scope's facts; keep a local
  `Dictionary<(long, long), int> declared` from `(s, r)` to the index in
  `state.Pending`, and the index of the scope's first entry. Step 1 applies
  `With` where `facts` has `(s, r)`, records the index, then adds. The
  synthesized block buffer (step 2) is added with
  `Layout = BuildBufferLayout(structTypeLayout, scopeName, false)` and
  `ElementType` from `GetType(structTypeLayout)`; `UnwrapGlobalScope`'s implicit
  buffer likewise from `element` (keep its comment about dropped resource
  fields).

## R4. Resources inside a `ConstantBuffer<T>`, and rule 9 (D13)

`SlangReflection.cs`:

- Step 1b of `Walk`, after the descriptor ranges:
  `NameNestedResources(structTypeLayout, declared, firstOfScope, state)`. For
  each binding range of type `CONSTANT_BUFFER` that passes `TryGetFirstRange`, is
  in `declared`, and whose leaf element is of kind `== STRUCT`
  (`TryGetStructElement`; test equality, rule 10's reason):
  - `set` and `slot` are those of the declared entry;
  - if the element's `UNIFORM` size is 0 (`HasUniformData` false), replace that
    entry with `Unnamed()` (comment: there is no buffer, and the first range is
    already the first thing inside it);
  - `CollectNested(element, baseOffset: 0, depth: 0, list)`, then for each
    `(Offset, Type, Facts)` give the facts to the first entry of this scope that
    is not `IsNamed` and has that set, `slot + Offset` and that binding type.
- `CollectNested`: over the element's binding ranges that pass
  `TryGetFirstRange`, `offset` = the element's
  `getDescriptorSetDescriptorRangeIndexOffset(s, r)` (skip sentinels), `type` =
  the element's range type. A `CONSTANT_BUFFER` range with a struct element adds
  itself only when that element has uniform data, then recurses with
  `baseOffset + offset`; any other range adds itself. Stop past
  `MaxMemberDepth`.
- `CollectSpaceCorrections`: where the record's space differs from the field's,
  record the correction for `(s, r + k)`, `k` from 0 up to
  `getBindingRangeDescriptorRangeCount(br)`, not only `(s, r)`. Comment: every
  range the declaration owns in this record; a `ConstantBuffer` inside a
  `ConstantBuffer` sits after the first.

## R5. Merge (D12)

`SlangReflection.cs`. The constructor, after `ApplyStages`:

```csharp
PendingBinding[] declarations = SortBySetAndSlot(state.Pending);

BuildBufferLayouts(declarations, out _bufferLayoutKeys, out _bufferLayouts);
Group(MergeIdentical(declarations), out _setIndices, out _setStarts, out _bindings);
```

- `SortBySetAndSlot`: `OrderBy(set).ThenBy(slot)`. It must be stable: walk order
  within a slot names a merged binding. Do not use `Array.Sort`.
- `Group(List<PendingBinding> sorted, ...)`: slicing only; the fact stamping goes.
- `static bool SameBuffer(in PendingBinding, in PendingBinding)`: both `Layout`
  null; or both non-null with equal `ElementType`, equal `Size`, equal
  `Refusal is null`, and sequence-equal `Members`.
- `MergeIdentical`: for each declaration in order, merge it into an earlier kept
  one at the same `(set, slot)` when its count is not zero, its count kind is not
  `Unknown`, the counts and `Type`s are equal and `SameBuffer` holds; otherwise
  keep it. A merge ORs `Stages` and `IsSpecializable` and keeps `ImageFormat`
  only when equal (else unknown). Name and layout stay the earlier one's. Compare
  no `VkDescriptorType` here.
- `BuildBufferLayouts` (calls `WithLayout` on every entry first): per
  `(set, slot)`, consider the declarations with a non-zero count, or all of them
  if none has one. The layout to report is the first non-null one among them; no
  entry if there is none. If any considered declaration is not `SameBuffer` with
  the first considered one, report instead
  `new SlangBufferLayout(name, 0, []) { Refusal = ... }`:

  ```
  Set {set} binding {slot} is declared more than once with different buffer element types ('{a}' and '{b}'), so there is no one layout to report at this binding. SlangVulkanMapping.MapBindings still maps it when the declarations share a descriptor type; to read their layouts, give them different [[vk::binding]]s.
  ```

  `TryGetBufferLayout` needs no change.

## R6. Push-constant sizes (D16)

`SlangVulkanMapping.cs`, `MapPushConstantRange`:
`Size = (range.Size + 3u) & ~3u`, with the comment "VkPushConstantRange.size must
be a multiple of 4." `MapPushConstantRanges` already calls it.

## R7. Copy check: the message only (D17)

**Do not change `Internal/SlangMismatchedCopy.cs`'s predicate.** Only its type
remarks gain one sentence: a copy between two arrays sized by one specialization
constant is reported too; SPIR-V allows it, but the modules `v2026.22` generates
for such arrays in buffers are invalid (spec E30).

`SlangProgram.cs`, in the `OpCopyLogical` message, replace everything from "The
known causes" up to, not including, `See \"Generated modules this package
refuses\"` with:

```
The causes measured on this Slang version are an interface-typed value in a buffer, and an array sized by a specialization constant in a buffer. For the first: reading such a field from an element of an RWStructuredBuffer or RasterizerOrderedStructuredBuffer (use a StructuredBuffer, or a read/write buffer of the interface type itself), and such a field in a struct nested inside a constant buffer or parameter block (declare the field directly in the block's element type, or read it from a StructuredBuffer). For the second: size the array with a compile-time constant.
```

## R8. The mapper merges equal descriptor types (D12)

`SlangVulkanMapping.cs`. Both `MapBindings` span overloads delegate to one

```csharp
private static DescriptorBinding[] MapSlots(
    ReadOnlySpan<SlangDescriptorBinding> bindings,
    SlangUnboundedCapacity? capacity);
```

`MapBindings(span)` passes `null`; `MapBindings(span, capacity)` keeps its
`ArgumentNullException.ThrowIfNull(capacity)` first. `MapSlots`:

1. **Check types, before `capacity` is asked anything.** Over the entries with a
   non-zero count: the first one at each `Slot` counts one result element; every
   later one at that `Slot` must have an equal `MapBindingType(Type)`, else throw
   `NotSupportedException` naming the first and this one:

   ```
   Descriptor binding {slot} is declared with two descriptor types: '{a}' ({a VkDescriptorType}) and '{b}' ({b VkDescriptorType}). A descriptor set layout binding has one descriptor type. Give the declarations different [[vk::binding]]s, or build this set layout yourself.
   ```

   Comment: a refused set must not leave the caller having reserved descriptors.
2. **Build one element per `Slot`**, in order of first appearance (the span need
   not be sorted), over every non-zero-count entry at it:
   - `Stages` OR'd;
   - the largest of the `Fixed` counts (0 if none);
   - if any entry's count is not `Fixed`, take the **first** such entry
     unmodified, call `entry.MapBinding()` when `capacity` is null (which refuses
     it as today) or `entry.MapBinding(capacity(entry))` otherwise (which keeps
     the zero-capacity `ArgumentOutOfRangeException`), and raise the count to
     that result's `Count` if larger. `capacity` is asked at most once per slot;
   - `Type` = the common mapped type; `BindingFlags` left default.

Zero-count entries take no part. A slot with one entry behaves as today. Compare
no Slang types here and substitute no descriptor type (no combined image sampler,
no mutable). Delete `CountMappable`: both its callers are the overloads that now delegate.
`MapBinding` is unchanged.

## R9. Export drift list

`tests/Ahjo.Vulkan.Slang.Native.Tests/SlangExportDriftTests.cs`: remove
`spReflection_getBindlessSpaceIndex` and its comment; add
`spReflectionTypeLayout_getBindingRangeDescriptorRangeCount` after
`spReflectionTypeLayout_getFieldBindingRangeOffset`, comment: "How many
descriptor ranges a declaration owns (SlangReflection.CollectSpaceCorrections and
TryGetFirstRange, issue #255)." No other entry loses its caller.

## R10. Tests

All in `tests/Ahjo.Vulkan.Slang.Tests`, driverless. Every "`None` and `Default`"
row runs both in one test.

**Delete** `SlangBindlessHeapTests.cs`, `SlangStageComparisonTests.cs`, and from
`ShaderFixtures.cs`: `DisagreeingStagesWithHandles` and everything under "The
bindless heap" (`HeapCompute`, `HeapTextureFields`, `HeapTextureBody`,
`HeapHandlePair`, the `Heap*` fixtures and `HandleSurfaceModule`). Keep
`DisagreeingStages` (reword: the package hands every module out, #286),
`SizedByUseInterface`, `SizedByUseParams`, `ReassignedInterfaceRead` and
`OneEntryPointCannotGenerate`.

**`SpirvDecorations.cs`** (add `using Ahjo.Vulkan.Native;`):
`public static VkDescriptorType ReadDescriptorType(ReadOnlySpan<uint> words, uint set, uint binding)`.
Take every variable decorated with that set and binding, unwrap arrays, and
classify the pointee: sampler, sampled image, acceleration structure; image by
`Dim` (Buffer: texel buffers; SubpassData: input attachment) and `Sampled`
(2 is storage); a struct is `STORAGE_BUFFER` in storage class `StorageBuffer` or
with `BufferBlock`, else `UNIFORM_BUFFER`. Throw `InvalidOperationException`
unless exactly one type results.

**`SlangEntryPointScopeTests.cs`** (line 89-97): replace the
`SlangDescriptorHeap` block with
`Assert.Equal(SpirvDecorations.ReadDescriptorType(words, set, binding), SlangVulkanMapping.MapBindingType(found.Type))`;
drop the unused `using`.

**`SlangResourceConformanceTests.cs`** (line 66): replace "The refusal is
cached: the second call throws it again." with "Nothing is kept on refusal: the
second call generates and refuses again." The assertion stays.

**`SlangGenerationTests.cs`:**

- Rename `Spirv_AFailure_IsCachedAndRethrownIdentically` to
  `Spirv_AFailure_IsThrownIdenticallyEveryTime`; comment: a second call throws
  what the first did. Body unchanged.
- `Spirv_AnEntryPointThatCannotGenerate_LeavesTheOthersUsable`: body unchanged;
  drop "The first call generates every entry point" from its comment.
- Replace `Spirv_StagesWithDifferentLayouts_AreRefused` with
  `Spirv_StagesWithDifferentLayouts_AreHandedOut` (same two rows, the known gap,
  #286): assert offsets 32 and 144 through `program.Spirv(...)` and that
  `Reflection.TryGetBufferLayout(1, 0, ...)` throws `NotSupportedException`.
  `OffsetOfSecondMember` reads `program.Spirv(entryPoint)`.
- Class summary: no "one code generation pass", no stage comparison.
- `MismatchedCopy_UnitCases` (the predicate does not change; these pin it): in
  `Module(...)` add `OpSpecConstant` (50) ids 30
  and 31 (uint, default 4), constants 32 = 2 and 33 = 3, and arrays
  (id, element, length): 40 (3, 30), 41 (4, 30), 42 (8, 30), 43 (4, 31),
  44 (3, 32), 45 (4, 2), 46 (4, 33), 47 (4, 32). Each case loads the second type
  and copies it to the first:

| Row | result, operand | reported |
|---|---|---|
| `arraysOfOneSpecializedLength` | 40, 41 | **true** |
| `arraysOfOneConstantLength` | 44, 47 | false |
| `arraysOfOneSpecializedLengthOtherElement` | 40, 42 | true |
| `arraysOfTwoSpecializedLengths` | 40, 43 | true |
| `arraysOfASpecializedAndAConstantLength` | 40, 44 | true |
| `arraysOfEqualConstantLengths` | 44, 45 | false |
| `arraysOfDifferentConstantLengths` | 44, 46 | true |

  Comments: on the first row, `spirv-val` accepts this module and the check
  refuses it, on purpose (spec D17, E30); on `arraysOfEqualConstantLengths`,
  `spirv-val` rejects it and the check is more lenient.
- New `Spirv_ACopyOfASpecializationSizedBufferArray_IsRefused(optimization)`,
  `None` and `Default`, over `ShaderFixtures.SpecializationSizedArrayCopy`, no
  conformance: `Spirv(0)` throws; the message contains `OpCopyLogical` and
  `specialization constant`. **Do not read `Reflection` in this test**: Slang
  throws from it, or ends the process, for this shape (spec E30).

**`ShaderFixtures.cs`, new:**

- `SpecializationSizedArrayCopy`:
  `[vk::constant_id(0)] const int N = 4; struct S { float v[N]; }; RWStructuredBuffer<S> buf;`
  and a compute entry point doing `S s = buf[id.x]; s.v[1] = 2; buf[id.y] = s;`.
- `private const string SharedTypes`: `Cam { float4x4 vp; float4 eye; }`,
  `A { float4 v; }`, `B { float2 a; float2 b; float4 w; }`,
  `Wrap<T> { T value; }`.
- `SharedCompute(declarations, body)`: `SharedTypes`, the declarations,
  `[[vk::binding(0, 7)]] RWStructuredBuffer<float4> gOut;`, one compute
  `computeMain(uint3 id : SV_DispatchThreadID)`.
- `SharedGraphics(declarations, vertexParameters, vertexValue, fragmentParameters, fragmentValue)`
  from `VertexHead` / `FragmentHead`.
- `Holder(declarations, parameters, expression)`: private types
  `Foo { float4 v; Texture2D t; SamplerState s; }`,
  `Only { Texture2D t; SamplerState s; }`,
  `N { ConstantBuffer<Foo> inner; float4 z; }`, then a fragment entry point from
  `FragmentHead`.
- `SpecializationSizedPushBlock`:
  `[vk::constant_id(0)] const int N = 4; struct S { float v[N]; }; [[vk::push_constant]] ConstantBuffer<S> pc; RWStructuredBuffer<float> gOut;`
  and a compute entry point doing `S s = pc; gOut[id.x] = s.v[id.y];`.

**New `SlangDuplicateBindingTests.cs`.** `B00` / `B01` =
`[[vk::binding(0, 0)]] ` / `[[vk::binding(0, 1)]] `.

`Reflection_DeclarationsThatMatch_AreOneBinding(which, set, slot, name, hasLayout)`,
`None` and `Default`, both attribution modes: exactly one binding at the slot with
that name; `TryGetBufferLayout` returns `hasLayout` (same name); every
`(set, binding)` of every module is reflected once with the module's descriptor
type and that entry point's stage; `MapBindings(_ => 16)` yields distinct slots;
for `entry*` rows `Stages` is `Vertex | Fragment`. The first row is the reviewer's
case.

| `which` | set, slot, name, layout | Program |
|---|---|---|
| `entryBoth` | 0, 0, `cam`, yes | both stages: `B00 uniform ConstantBuffer<Cam> cam` |
| `entryBothOtherName` | 0, 0, `cam`, yes | the fragment one named `view` |
| `globalAndEntry` | 1, 0, `gCam`, yes | global `B01 ConstantBuffer<Cam> gCam` used by the vertex stage; `B01 uniform ... cam` on the fragment stage |
| `globalAndGlobal` | 1, 0, `gA`, yes | `B01` `gA`, `gB`: `ConstantBuffer<A>` |
| `threeGlobals` | 1, 0, `gA`, yes | the same plus `B00 ConstantBuffer<A> gC` (rule 9) |
| `textureElementTypes` | 0, 0, `t`, no | `B00` `Texture2D<float4> t[]`, `Texture2D<uint4> u[]`, `TextureCube<float4> c[]`, all used |
| `structuredSameElement` | 0, 0, `a`, yes | two `StructuredBuffer<A>` arrays |
| `byteBuffers` | 0, 0, `a`, no | two `ByteAddressBuffer` arrays |
| `typedElementTypes` | 0, 0, `a`, no | `Buffer<float4> a[]`, `Buffer<uint4> b[]` |
| `genericSameArguments` | 1, 0, `a`, yes | two `ConstantBuffer<Wrap<float4>>` |
| `entryBlocks` | 1, 0, `m`, yes | both stages: `B01 uniform ParameterBlock<M> m`, `M { float4 v; Texture2D t; }` |
| `entryBlocks` | 1, 1, `t`, no | the same |

`Reflection_MergedImages_KeepOnlyAnAgreedFormat`: two `RWTexture2D<float4>`
arrays at `B00` with `image_format` (`r32f`, `rgba16f`) gives unknown; twice
`rgba16f` keeps it.

Every theory below first asserts, through a helper
`AssertShared(reflection, set, names, layout)`, that the entries at slot 0 carry
`names` in order and that `TryGetBufferLayout(set, 0)` throws containing
"different buffer element types" (`refused`), reports under the first name
(`reported`), or returns `false` (`none`).

| `which` | Declarations at one binding |
|---|---|
| `otherStructs` | `ConstantBuffer<A>`, `<B>`, named `gA`, `gB` |
| `entryOtherStructs` | entry-point `ConstantBuffer<A> a` / `<B> b` on two stages |
| `globalAndEntryTexture` | global `ConstantBuffer<Cam> gCam`, fragment `uniform Texture2D t` |
| `twinStructs` | `ConstantBuffer<A> a`, `ConstantBuffer<C> c`, `struct C { float4 v; }` |
| `genericOtherArguments` | `ConstantBuffer<Wrap<float4>> a`, `<Wrap<uint4>> b` |
| `structuredElementTypes` | `StructuredBuffer<A> a[]`, `<B> b[]` |
| `scalarElementTypes` | `StructuredBuffer<float4> a[]`, `<uint4> b[]` |
| `byteAndStructured` | `ByteAddressBuffer a[]`, `StructuredBuffer<A> b[]` |
| `dataLayouts` | `ConstantBuffer<P> x`, `ConstantBuffer<P, ScalarDataLayout> y`, `P { float a; float3 b; float c; }` |
| `readAndReadWrite` | `StructuredBuffer<A> a[]`, `RWStructuredBuffer<A> b[]` |
| `arrayCounts` | `ConstantBuffer<A> a[2]`, `b[3]` |
| `textureAndSampler` | `Texture2D t`, `SamplerState s` |
| `textureAndImage` | `Texture2D t`, `RWTexture2D r` |
| `textureCounts` | `Texture2D a[4]`, `b[]` |
| `twoKernels` | `RWStructuredBuffer<A> a`, `<B> b`; compute `first` writes `a`, `second` writes `b` |

`MapBindings_DeclarationsOfOneDescriptorType_AreOneBinding(which, set, names, layout, type, count)`:
`MapBindings(_ => 16)` yields exactly one element at slot 0 with `type`, `count`,
the OR of the entries' `Stages`, and default `BindingFlags`.

| `which` | set, names, layout | type, count |
|---|---|---|
| `otherStructs` | 1, `gA gB`, refused | `UNIFORM_BUFFER`, 1 |
| `entryOtherStructs` | 0, `a b`, refused | `UNIFORM_BUFFER`, 1 |
| `twinStructs` | 1, `a c`, refused | `UNIFORM_BUFFER`, 1 |
| `genericOtherArguments` | 1, `a b`, refused | `UNIFORM_BUFFER`, 1 |
| `structuredElementTypes` | 0, `a b`, refused | `STORAGE_BUFFER`, 16 |
| `scalarElementTypes` | 0, `a b`, refused | `STORAGE_BUFFER`, 16 |
| `byteAndStructured` | 0, `a b`, refused | `STORAGE_BUFFER`, 16 |
| `dataLayouts` | 1, `x y`, refused | `UNIFORM_BUFFER`, 1 |
| `readAndReadWrite` | 0, `a b`, reported | `STORAGE_BUFFER`, 16 |
| `arrayCounts` | 1, `a b`, reported | `UNIFORM_BUFFER`, 3 |
| `textureCounts` | 0, `a b`, none | `SAMPLED_IMAGE`, 16 |
| `twoKernels` | 0, `a b`, refused | `STORAGE_BUFFER`, 1 |

`MapBindings_SameNamedStructsFromTwoModules_AreOneBinding`: two modules loaded
into one session, each with its own `struct Cam { float4 eye; }`; `vertexMain`
and `fragmentMain` take `[[vk::binding(0, 0)]] uniform ConstantBuffer<Cam>` named
`cam` and `view`; compose `[vertex module, fragment module, vertex entry,
fragment entry]` with `session.CreateProgram()`. `AssertShared(..., 0, "cam view",
refused)`; `MapBindings()` gives one `UNIFORM_BUFFER` with `Vertex | Fragment`.

`MapBindings_DeclarationsOfTwoDescriptorTypes_AreRefused(which, set, names, layout, first, second)`:
both overloads throw the same message, containing both quoted names and both
`VK_DESCRIPTOR_TYPE_*` names, with `capacity` never called.

| `which` | set, names, layout | types |
|---|---|---|
| `globalAndEntryTexture` | 1, `gCam t`, refused | `UNIFORM_BUFFER`, `SAMPLED_IMAGE` |
| `textureAndSampler` | 0, `t s`, none | `SAMPLED_IMAGE`, `SAMPLER` |
| `textureAndImage` | 0, `t r`, none | `SAMPLED_IMAGE`, `STORAGE_IMAGE` |

Hand-built entries, helper `Entries(counts)`: one `SLANG_BINDING_TYPE_TEXTURE`
entry per token, all at slot 0, named `b0`, `b1`, ..., with stages Vertex,
Fragment, Compute in turn; a number is `Fixed`, `u` `Unbounded`, `?` `Unknown`.

- `MapBindings_ASharedBinding_TakesTheLargestCount(counts, capacity, expected, asked)`:
  one element with count `expected`, `capacity` asked exactly about `asked`
  (names, space separated), stages the OR of the non-zero entries'. Rows:
  `("4 u", 2, 4, "b1")`, `("4 u", 9, 9, "b1")`, `("u 4", 9, 9, "b0")`,
  `("u u", 7, 7, "b0")`, `("u ?", 7, 7, "b0")`, `("? 3 u", 2, 3, "b0")`,
  `("2 5 3", 0, 5, "")`, `("0 u", 6, 6, "b1")`, `("0 3", 0, 3, "")`.
- `MapBindings_ASharedBindingWithAnUnsizedEntry_NeedsACapacity`: `"4 u"` without
  a capacity throws; the message contains `'b1'` and `unbounded`.
- `MapBindings_ACapacityOfZero_IsRefused`: `"4 u"`, capacity 0:
  `ArgumentOutOfRangeException`.
- `MapBindings_AnUnsortedSpan_IsGroupedByBinding`: entries (slot 3, count 1,
  `RAW_BUFFER`, Vertex), (slot 1, 2, `RAW_BUFFER`, Fragment), (slot 3, 6,
  `MUTABLE_RAW_BUFFER`, Fragment) map to slots `[3, 1]` with counts `[6, 2]`,
  slot 3 with `Vertex | Fragment`. Then (slot 0, unbounded, raw), (slot 1, 1,
  raw), (slot 1, 1, `SAMPLER`) throws with `capacity` never called.

`Reflection_AZeroLengthArray_DoesNotConflict`: `B01 Texture2D z[0]` and
`B01 ConstantBuffer<A> o`: two entries `z`, `o`; `MapBindings` returns one; the
layout at (1, 0) is `o`.

**New `SlangConstantBufferResourceTests.cs`.**

`Reflection_ResourcesInsideAConstantBuffer_AreReportedWhereTheyAreEmitted(which, expected)`,
`None` and `Default`: the multiset of `name set binding` over all bindings equals
`expected`; every binding the module declares is reflected once under the
`OpName`'s last dotted part with the module's descriptor type. `Use` =
`cb.v + cb.t.Sample(cb.s, uv)`, `UseN` =
`n.z + n.inner.v + n.inner.t.Sample(n.inner.s, uv)`, `At3` =
`[[vk::binding(0, 3)]]`, `Globals` = `Texture2D g0; Texture2D g1;`, also read by
the expression.

| `which` | Program | `expected` |
|---|---|---|
| `global` | `ConstantBuffer<Foo> cb` | `cb 0 0;t 0 1;s 0 2` |
| `entry` | the same as a `uniform` parameter | `cb 0 0;t 0 1;s 0 2` |
| `globalResourcesOnly` | `ConstantBuffer<Only> cb` | `t 0 0;s 0 1` |
| `entryResourcesOnly` | as a parameter | `t 0 0;s 0 1` |
| `entryAfterGlobals` | `Globals`, parameter `ConstantBuffer<Foo> cb` | `g0 0 0;g1 0 1;cb 0 2;t 0 3;s 0 4` |
| `entryResourcesOnlyAfterGlobals` | `Globals`, parameter `ConstantBuffer<Only> cb` | `g0 0 0;g1 0 1;t 0 2;s 0 3` |
| `entryBlock` | `Globals`, parameter `ParameterBlock<Q> pq`, `Q { float4 q; ConstantBuffer<Foo> inner; }` | `g0 0 0;g1 0 1;pq 1 0;inner 1 1;t 1 2;s 1 3` |
| `resourcesOnlyNested` | `ConstantBuffer<O2> k`, `O2 { Only o; ConstantBuffer<Only> c; }` | `t 0 0;s 0 1;t 0 2;s 0 3` |
| `nested` | `ConstantBuffer<N> n` | `n 0 0;inner 0 1;t 0 2;s 0 3` |
| `nestedInASet` | `At3 ConstantBuffer<N> n` | `n 3 0;inner 3 1;t 3 2;s 3 3` |
| `nestedInASetOnAnEntryPoint` | as a parameter | the same |
| `nestedInASetInAStruct` | `Bd { Texture2D q; ConstantBuffer<N> n; }`, `At3 Bd bd` | `q 3 0;n 3 1;inner 3 2;t 3 3;s 3 4` |
| `nestedInASetArray` | `At3 ConstantBuffer<N> n[2]`, using both elements | `n 3 0;inner 3 1;t 3 2;s 3 3` |
| `nestedInASetTwice` | `Two { ConstantBuffer<Foo> i; ConstantBuffer<Foo> j; }`, `At3 ConstantBuffer<Two> n` | `i 3 0;t 3 1;s 3 2;j 3 3;t 3 4;s 3 5` |
| `nestedInASetDeep` | `M { ConstantBuffer<Foo> inner; float4 y; }`, `D { ConstantBuffer<M> mid; float4 z; }`, `At3 ConstantBuffer<D> n` | `n 3 0;mid 3 1;inner 3 2;t 3 3;s 3 4` |
| `nestedInASetBlock` | `Q { float4 q; ConstantBuffer<N> n; }`, `At3 ParameterBlock<Q> pq` | `pq 3 0;n 3 1;inner 3 2;t 3 3;s 3 4` |
| `nestedInASetBesideTheSameSlot` | `nestedInASet` plus `[[vk::binding(1, 0)]] ConstantBuffer<Foo> real` | `n 3 0;inner 3 1;t 3 2;s 3 3;real 0 1;t 0 2;s 0 3` |
| `nestedInTwoSets` | `At3 ... a`, `[[vk::binding(0, 4)]] ... b` (both `ConstantBuffer<N>`), and `real` | `a 3 0;inner 3 1;t 3 2;s 3 3;b 4 0;inner 4 1;t 4 2;s 4 3;real 0 1;t 0 2;s 0 3` |
| `nestedInASetBesideAPushBlock` | `At3 ... n`, a push block, `ConstantBuffer<Foo> other` | `n 3 0;inner 3 1;t 3 2;s 3 3;other 0 0;t 0 1;s 0 2` |
| `mixedInASet` | `M { Texture2D a; float4 v; ConstantBuffer<Foo> inner; SamplerState z[3]; RWTexture2D<float4> w; }`, `[[vk::binding(4, 2)]] ConstantBuffer<M> m` | `m 2 4;a 2 5;inner 2 6;t 2 7;s 2 8;z 2 9;w 2 10` |

Further tests in the same class:

- `Reflection_ABufferInsideABuffer_HasALayout`: `nestedInASet`,
  `TryGetBufferLayout(3, 1)` is `inner`, size 16.
- `Reflection_AnImageInsideABuffer_KeepsItsFormat`:
  `I { float4 v; [[vk::image_format("r32f")]] RWTexture2D<float> img; }` in a
  `ConstantBuffer<I>`; `img` reports `r32f`.
- `Reflection_ABufferWithNoDescriptor_NamesNothingElse`:
  `SpecializationSizedPushBlock`; set 0 holds exactly `gOut`.
- `MapPushConstantRange_RoundsTheSizeUpToAMultipleOfFour(declarations, parameters, expression, reflected, mapped)`:
  range and layout sizes equal `reflected`; both mapper methods give `mapped`.
  Rows: global push block of three `uint8_t` (3, 4); parameter
  `uniform uint16_t k` (2, 4); `uniform float f` (4, 4).

## R11. Documentation

XML docs:

- `SlangProgram.cs`: type remarks, `Spirv` "also refuses two shapes of invalid
  SPIR-V ... see its remarks (#255)". `Warnings`: "Grows as code is generated:
  each entry point's first successful `Spirv` call appends what the backend
  said. A failure never lands here". `Spirv`: code is generated once per index
  and cached on success; a failed or refused entry point is generated again and
  throws the same way; **two** checks (delete the third bullet); add "Entry
  points of one program can be generated with different layouts for an interface
  block with no `[anyValueSize(N)]`; both are handed out (#286)." Exception text:
  drop the disagreement clause.
- `SlangDescriptorBinding.Name`: resources inside a `ConstantBuffer<T>` are named
  by their field; a binding merged from several declarations takes the first's, in
  the order of D12. `Stages`: the union for a merged binding. `ImageFormat`:
  unknown when merged declarations disagree.
- `SlangReflection.Bindings`: matching declarations are one entry; others are
  separate entries with one `Slot`, which `MapBindings` merges or refuses.
  `TryGetBufferLayout`: add the second `NotSupportedException` cause.
- `SlangVulkanMapping.MapBindings`, both overloads: one binding per `Slot`
  (the R8 rules: type, largest count, stages, one capacity question about the
  first unsized entry, the returned `Count` is what a pool is sized from, no
  `BindingFlags`, and a variable descriptor count must not be below a fixed
  array sharing the binding); the result can be shorter than the span; add the
  type refusal to `<exception>`; `MapBinding` and hand-built layouts are not
  checked. `MapPushConstantRange`: rounds up; push that many bytes.
- `SlangUnboundedCapacity` remarks: for a binding number declared more than
  once it is asked once, about the first unsized declaration.
- `SlangReflection.TryGetPushConstantLayout` (remarks), `PushConstantRanges`,
  `SlangPushConstantRange.Size`, `SlangBufferLayout.Size`: both sizes are as
  declared and may not be a multiple of 4; the mapped range's `Size` is the byte
  count for `vkCmdPushConstants`, with the tail zeroed. Remove the claim that the
  reflected sizes are the bytes to push.

`README.md`:

1. "Generated modules this package refuses": **two** checks, four table rows
   (cast; the two interface copy causes; a copy of a buffer array sized by a
   specialization constant, "size the array with a compile-time constant");
   delete the disagreement row, "What the third check compares" and "The first
   `Spirv` call generates every entry point".
2. In its place, "**Not detected: layouts that differ between entry points.**"
   Without `[anyValueSize(N)]` each entry point sizes an interface value itself,
   so two can read one buffer two ways; nothing reports it (#286); declare the
   attribute.
3. "**Known to crash or hang the compiler**", all on `v2026.22`: a zero-argument
   `abort()`; an entry-point `uniform` array of an interface; a write of an
   interface field through a pointer (hangs, linux-x64); **reading an element of
   an array of an interface (`IFoo two[2]`) held in an element of a read-only
   `StructuredBuffer`** (crashes `Spirv`); a specialization-constant-sized array
   in a buffer (`Reflection` throws on win-x64 and ends the process on linux-x64;
   some such shapes fail in `Link`). Say that `PerEntryPointUsage` reflection
   generates every entry point.
4. "Known to produce invalid SPIR-V that is handed out": add reads of a
   specialization-sized buffer array that copy no struct of arrays logically (an
   element read, a whole-struct load), and two `ParameterBlock`s bound to one
   explicit set.
5. "Resource-carrying implementations": delete the descriptor-handle alternative.
6. "Reflection-driven layouts": replace the heap sentences with: "**Descriptor
   handles are not reflected.** A program that uses `DescriptorHandle` binds a set
   that Slang chooses. `Bindings`, `DescriptorSetCount` and `SetLayoutSlotCount`
   do not include it, so a pipeline layout built from reflection is missing it;
   this package does not report that set (#287)." Delete the section "Descriptor
   handles (the bindless heap)" and every link to it. After the sample, add the
   push-size rule of the XML docs.
7. New "### Two declarations on one binding" after "Three names, and which one to
   key on": reflection's merge of identical declarations and the naming rule
   (composition order); zero-count arrays; that `Bindings` can still list a slot
   twice and `MapBindings` returns one binding for it when the descriptor types
   are equal (bindless buffers of different element types, read-only with
   read/write, different counts, compute kernels sharing a binding), with the
   largest count and every stage; the capacity rules of R8; the refusal for two
   types (a texture with a sampler is one: no combined image sampler is
   substituted) and building that set by hand from `Bindings`;
   `TryGetBufferLayout` throwing for differing buffers even where the binding
   maps; that `MapBinding` is unchecked; and that structured data layouts are not
   told apart (#282). In "Three names", a resource inside a `ConstantBuffer<T>`
   is named by its field too.
8. "Entry-point uniform parameters": two entry points declaring one resource at
   one explicit binding give one binding with both stages.
9. "Interface values in buffers", "Stage flags", "What reflection refuses rather
   than guesses", "What this package does not do yet": remove statements about the
   third check, the heap and "every entry point" except for
   `PerEntryPointUsage`; add the binding refusal to the refusals and the heap to
   the reflection gaps (#287).

`CLAUDE.md`:

1. `abort()` bullet: "`Spirv` for the entry point that reaches it crashes, and so
   does `PerEntryPointUsage` reflection."
2. "Resource-carrying implementations (#255)": replace "One generation pass, three
   checks" with: `Spirv` generates the requested entry point and applies the cast
   check, then the copy check, before caching; keep the two-family retirement
   note, and add that the copy check also refuses a copy of a buffer array sized
   by a specialization constant: keep the predicate (spec D17). Delete "The descriptor heap" and "The stage comparison" bullets; add one
   bullet: the comparison was withdrawn (#286; do not reintroduce it by making one
   entry point's generation depend on another's). "Invalid output no check
   catches": add the E30, E31 and two-block shapes.
3. Rule 6: facts are keyed by the declaration's `(s, r)` and travel with it; a
   binding range owning no descriptor range is skipped, because its indices are
   another declaration's; a `ConstantBuffer`'s contents are named from its
   element's ranges at `buffer slot + offset`.
4. Rule 9: the correction covers every range the declaration owns; without it a
   nested buffer lands in set 0 and can merge with a real binding.
5. Rule 13 keeps its number (rule 14 is referenced) and becomes: "**The set
   `DescriptorHandle` binds is not reflected** (#287)", with one sentence that the
   index Slang reports is reserved even when unused.
6. "Four further constraints": add the two-descriptor-type refusal and the
   layout refusal for differing buffers, and count again.
7. Replace the "One more refusal was considered for #180 and deliberately not
   added" paragraph with: "**Slot uniqueness is checked (reversing #180's OPEN-1,
   2026-11-29).**" and the rule of D12 in four sentences: reflection merges on
   Slang facts only; the mapper merges what is left by equal `VkDescriptorType`,
   with the largest count, and refuses two types; never refuse in the
   constructor; do not compare `VkDescriptorType` in reflection.

Then `python tools/sync-codex.py` and `--check`. No benchmark change: nothing
here is on a per-frame path.

## R12. Upstream note (nothing is filed)

- New `docs/upstream/slang-nested-struct-interface-copy.slang`:

```slang
interface IShade { float4 shade(); }
struct Small : IShade { float a; float4 shade() { return float4(a); } }
struct Huge : IShade { float4x4 m; float4x4 n; float4 shade() { return mul(m, n[0]); } }
struct Params { IShade surface; float4 after; }
struct Outer { Params p; float4 tail; }
ConstantBuffer<Outer> gO;
[shader("fragment")]
float4 fragmentMain(float4 p : SV_Position) : SV_Target
{
    IShade s = gO.p.surface;
    if (p.x > 0.5) { Huge h; h.m = float4x4(p, p, p, p); h.n = h.m; s = h; }
    return s.shade();
}
```

- `docs/upstream/slang-rwstructuredbuffer-interface-copy.md`:
  - a section "Second family: a nested struct in a block" with the command
    `slangc slang-nested-struct-interface-copy.slang -target spirv -profile spirv_1_5 -entry fragmentMain -stage fragment -conformance "Small:IShade=0" -o out.spv`
    and `spirv-val --target-env vulkan1.2 out.spv`. Measured 2026-11-29 on
    `v2026.22`, `-O0` and `-O1`: exit 0, no output, invalid (`Result Type does
    not logically match the Operand type`), also with `ParameterBlock<Outer>`
    (win-x64);
    with `StructuredBuffer<Outer>` and `gO[0].p.surface`, valid. win-x64 and
    linux-x64 hashes of the constant-buffer and structured forms are identical.
  - the issue text pasted upstream still ends before "When to remove the check";
    keep the new section above it.
  - "When to remove the check": only when a **pinned** Slang emits valid modules
    for **both** commands. Delete `Internal/SlangMismatchedCopy.cs` and its call in
    `SlangProgram.Spirv`; in `SlangGenerationTests.cs` delete
    `MismatchedCopy_UnitCases` with the `Module` helper,
    `Spirv_ReadOfAnInterfaceFieldFromReadWriteMemory_IsRefused` and
    `Spirv_AnInterfaceInANestedStructOfABlock_IsRefused`; keep
    `Spirv_ReadOnlyOrUntouchedInterfaceMemory_Emits`,
    `Spirv_TheAlternativesTheMessageNames_Emit` and the fixtures. If only one
    family is fixed, keep the check.
  - in the same section: removing the check also stops refusing copies of buffer
    arrays sized by a specialization constant. Delete
    `Spirv_ACopyOfASpecializationSizedBufferArray_IsRefused` (keep its fixture),
    run that module through `spirv-val`, and if it is still invalid, move the
    shape to the README's list of invalid output that is handed out.
- `docs/upstream/README.md`: name both sources in the copy row.
- Run both repros once with the staged `slangc` and confirm the results.

## R13. Verify and update the PR

1. `dotnet test --project tests/Ahjo.Vulkan.Slang.Tests/Ahjo.Vulkan.Slang.Tests.csproj -c Release`:
   all pass, zero warnings, `AHJO_VULKAN_TIER` unset, no `--filter` on the final
   run. The prototype ran 390 tests; a reference, not a target.
2. `dotnet test --project tests/Ahjo.Vulkan.Slang.Native.Tests/Ahjo.Vulkan.Slang.Native.Tests.csproj -c Release`.
3. `python tools/sync-codex.py --check` exits 0.
4. Each prints nothing (over `src/Ahjo.Vulkan.Slang` and `tests`, excluding `bin`
   and `obj`; `*.cs` and `*.md`):
   - `TryGetBindlessHeap|SlangBindless|SlangDescriptorHeap|__slang_resource_heap|descriptor-handles-the-bindless-heap`
   - `SlangBlockLayout|FindLayoutConflicts|ReadInterfaceSlots|HoldsInterface|GenerateAll|TryGetModule`
   - `first [^.]*call generates|different layouts for one block|[Tt]hree checks`
   - `deliberately not added`
   - `[Tt]he refusal is cached|failures are cached|failure is remembered|refusal is recorded|recorded and rethrown`
5. Both upstream repros give their stated results.
6. **Stop and report**, changing no rule or predicate, if: a row of a new
   theory fails; an existing test fails for a reason this plan does not name; the
   merge or the mapper refusal hits an existing fixture; or a test run crashes or
   hangs.

PR title:
`Slang: refuse invalid SPIR-V, reflect entry-point scopes, and merge shared bindings`

PR description (`Closes #255`, update the existing one):

- behaviour changes: `Spirv` throws where it returned an invalid module (two
  shapes); declarations sharing a binding are one entry when they match;
  `MapBindings` returns one binding per slot, with the largest count, and throws
  for two descriptor types on one slot, where it used to return an invalid
  layout; `TryGetBufferLayout` and the push members throw
  where they cannot report; entry-point uniforms appear in reflection, so
  `SetLayoutSlotCount` can grow; `PushConstantRanges` throws for more than one
  push block; resources inside a `ConstantBuffer<T>` have names, and nested
  buffers in an explicit set are reported in that set instead of set 0; mapped
  push-constant sizes are rounded up to 4; no new public API;
- not covered: layouts differing between entry points (#286) and descriptor
  handles (#287); the README's crash and invalid-output lists; full SPIR-V
  validation (#284);
- downstream, aggregates only (spec E32): no shared binding in 233 linked shader
  files, reflection output unchanged by this revision, all push sizes multiples
  of 4, no batch-mapper call; the effects of the earlier steps stand as already
  described (two of its tests will throw, by code reading).

Keep to aggregate facts about the private consumer: no commit hashes and no file,
type or test names from it.
