# Issue #255: resource-carrying implementations behind a type conformance

Plan: `../plans/2026-11-28-issue-255-conformance-resources.md`

> **Status, 2026-11-28.** E1 to E10 and D1 to
> D4 are the first design, implemented as plan steps 1 to 8. The scope was then
> widened twice to close the remaining gaps (W0 and E11 to E21). The human
> decided every item: **D1 to D5, D6 (the opt-in heap), D9, D10 and D11 ship; D8
> does not.** That combination was prototyped as a whole (E22);
> this revision of the documents awaits the human's sign-off.
>
> **Revised, 2026-11-28, during implementation: D10 is redesigned.** As designed
> it refused valid programs (E23). E24 measures the replacement; E16, E19 and E22
> carry corrections. The human chose "redesign it"; the new D10 awaits
> sign-off. Dated notes mark the places where later measurement corrects an
> earlier statement.
>
> **Revised, 2026-11-29, after the review of PR #285.** See "Revision 2" near the
> end: shared bindings are merged (D12), D6 and D10 are **withdrawn** (D14, D15),
> and several smaller defects are fixed (D13, D16 to D18). E25 to E34 are its
> evidence. **Approved by the human on 2026-11-29**, with the answers under
> "Decided at sign-off".

## Problem

`SlangProgramBuilder.AddTypeConformance` is the route this package ships for an
interface-typed parameter instead of `specialize()`
(`src/Ahjo.Vulkan.Slang/SlangProgramBuilder.cs:28-39`). **When the only
conformance names a type that holds a resource, `SlangProgram.Spirv` returns an
invalid SPIR-V module with no diagnostic and no failing result code**
(`SlangProgram.cs:187-240` checks only the result code, the blob pointer and the
blob size). Reflection and `SlangVulkanMapping` succeed too, so nothing in the
chain tells the caller that the module cannot be loaded.

Three statements in the repo say this route was verified:

- `src/Ahjo.Vulkan.Slang/SlangProgramBuilder.cs:35-37` ("verified to link and
  emit valid SPIR-V for that same shader");
- `src/Ahjo.Vulkan.Slang/CLAUDE.md:137-140` (point 2 of the `Specialize`
  decision, naming `Compose_TypeConformance_Links` as the test);
- `src/Ahjo.Vulkan.Slang/README.md:207-209`.

The test they rest on, `Compose_TypeConformance_Links`
(`tests/Ahjo.Vulkan.Slang.Tests/SlangProgramBuilderTests.cs:108-137`), uses
`InterfaceSurfaceModule` (`ShaderFixtures.cs:202-227`), whose implementations
hold one `float4` each, and asserts only the SPIR-V magic number.

## Evidence

Measured 2026-11-28 on Slang `v2026.22` (the pin, `Directory.Build.props:46`),
`spirv-val` from SPIRV-Tools `v2026.4` with `--target-env vulkan1.2`.

### E1. Method and coverage

A scratch console project outside the repo drove the public wrapper
(`SlangProgramBuilder`, `SlangProgram.Spirv`, `SlangReflection`,
`SlangVulkanMapping`), one process per cell, one run per cell.

| Platform | How | Cells | Process crashes | Modules emitted |
|---|---|---|---|---|
| win-x64 | `dotnet build` of the probe | 692 | 0 | 488 |
| linux-x64 | WSL2 Ubuntu; the probe published self-contained for `linux-x64`; official `slang-2026.22-linux-x86_64.tar.gz`, SHA-256 equal to `SlangLinuxX64Sha256` | 692 | 0 | 488 |

- 692 cells = 55 shader shapes x {`None`, `Default`, `High`, `Maximal`} x
  {`Legacy`, `Slang2025`, `Slang2026`}, plus 8 shapes x {`None`, `Default`} x
  {`Legacy`, `Slang2026`}.
- **All 488 modules are byte-identical between the two platforms**, and no cell
  differs in outcome or reflection. Every Linux cell's header line reads
  `slang=2026.22 rid=linux-x64`, so the Linux library was the one loaded.
- Of the 488, 267 fail `spirv-val` and 221 pass.
- Matrix layout was not varied: no fixture's outcome can depend on it.
- The plan's exact test fixtures (three implementations declared in one module; a
  conformance on the concrete `Layered` block) were run separately on win-x64
  only: 24 cells, 8 invalid and 8 valid modules, the rest `E41014`, all as the
  tables below describe. They are not part of the counts above.

A reduced shader compiled with the pinned `slangc` (`-conformance`), 3 runs per
combination of {2 shaders} x {3 conformance sets} x {`-std 2026`, `-std 2018`} x
{`-O0`, `-O1`} on both platforms, gave the same split (E4) with identical hashes
across platforms. The defect is not in the wrapper.

### E2. What the invalid module is

The issue's `Glossy` (`float4 tint; Texture2D albedo; SamplerState samp;`)
behind `ParameterBlock<ISurface>`:

```
%98  = OpCompositeConstruct %v2uint %264 %267
%100 = OpBitcast %99 %98          ; %99  = OpTypeImage
%103 = OpCompositeConstruct %v2uint %270 %273
%105 = OpBitcast %104 %103        ; %104 = OpTypeSampler

error: Expected Result Type to be a pointer or int or float vector or scalar type: Bitcast
```

Slang packs each resource into the existential value buffer as a `uint2` and
casts those words to the opaque type. A `StructuredBuffer` field produces the
pointer variant: `OpBitcast %_ptr_StorageBuffer_...`, rejected as `Instruction
may not return a logical pointer`.

**This is not the failure #170 recorded.** On the `specialize()` path the texture
and sampler split out of the struct as `UniformConstant` variables with no
`DescriptorSet` or `Binding` (`VUID-StandaloneSpirv-UniformConstant-06677`). On
the conformance path nothing is split out: across all 488 modules there is no
descriptor-backed variable without both decorations.

### E3. Reflection and the Vulkan mapping against the SPIR-V (issue step 3)

| Program | SPIR-V `(set, binding)` | Reflection / `MapBindings` |
|---|---|---|
| `ParameterBlock<ISurface>`, `Glossy` or `Layered` conformed (invalid) | `gSurface` (1,0) `Uniform`; no texture or sampler variable | (1,0) one `UNIFORM_BUFFER`, nothing else |
| `ParameterBlock<Glossy>` (control) | (0,0) uniform, (0,1) `albedo`, (0,2) `samp` | identical: `UNIFORM_BUFFER`, `SAMPLED_IMAGE`, `SAMPLER` |
| `ParameterBlock<Layered>` (control) | (0,0), (0,1) to (0,3) images, (0,4) sampler | identical |
| link-time `extern struct Surface` exported as `Glossy` | same as the `Glossy` control | identical |

So reflection agrees with the decorations everywhere there is a decoration. What
it cannot do on the invalid shape is warn: the one binding it reports is correct,
and no descriptor layout exists that would make the resources reachable, because
the shader reads them out of the buffer's bytes.

No entry point lost a reflected resource to dead-code elimination at `Default` in
any valid module. The one reflected binding absent from a module is the vertex
stage of a vertex+fragment program, which does not read the block.

### E4. Which shapes fail, and how

Identical on both platforms. Unless a row says otherwise, the outcome held at
every optimization level and language version run.

| Shape | Outcome |
|---|---|
| **One conformance**, resource used: `Glossy`; `Layered`; declared next to other implementations; through `ParameterBlock`, `ConstantBuffer`, `StructuredBuffer<ISurface>`, an `ISurface` field in a struct, a `uniform` entry-point parameter; three-module composite; vertex+fragment; compute | **invalid module, no diagnostic** |
| One conformance, field kind: `Texture2D`, `Sampler2D`, `SamplerState` alone, `SamplerComparisonState`, `RWTexture2D`, `Buffer<float4>`, nested struct of resources, `RaytracingAccelerationStructure` | **invalid** (`OpBitcast` to an opaque type) |
| One conformance, field kind: `StructuredBuffer`, `RWStructuredBuffer` | **invalid** (`OpBitcast` to a logical pointer) |
| One conformance, field declared and never read: `Texture2D`, `SamplerState`, texture + sampler, `Sampler2D`, `SamplerComparisonState`, `Buffer<float4>`, nested struct of resources, `RaytracingAccelerationStructure` | **invalid at `None`**, valid at `Default` (texture + sampler also at `High`, `Maximal`) |
| One conformance, field declared and never read: `RWTexture2D`, `StructuredBuffer`, `RWStructuredBuffer` | valid at `None` and `Default` |
| Two conformances where any holds a resource (including one plain + one resource) | `error[E41014]: type cannot be packed for dynamic dispatch` |
| One conformance, field kind: `ConstantBuffer`, `ParameterBlock`, `ByteAddressBuffer`, `RWByteAddressBuffer`, `RayQuery`, `SubpassInput` | `error[E41014]` |
| One conformance, texture array field | `error[E56004]` |
| One conformance, `AppendStructuredBuffer`, `Atomic<uint>` or unsized array field; a global `ISurface gSurface;` | `error[E99997]` internal error (an exception, no crash) |
| Resource implementation declared, only a plain one conformed | valid |
| A conformance for a type used concretely or dispatched statically | valid, bindings match |
| Plain data; a `float4*` field | valid |
| `Texture2D.Handle` / `SamplerState.Handle` / `StructuredBuffer<T>.Handle` fields | valid, but see E7 |
| `dyn interface ISurface` with an opaque member; `[anyValueSize(64)]` on the interface | load fails, `error[E33080]` |
| `ParameterBlock<dyn ISurface>` | load fails, `error[E31201]: modifier not allowed` |
| `uint` fields indexing global unbounded arrays (two conformances) | valid, arrays reflect as `Unbounded` |
| Link-time `extern struct` / `export struct` | valid, bindings match |

Adding the target capability `spvBindlessTextureNV` or `spvDescriptorHeapEXT`
(`Default` / `Slang2026`, `Glossy`) leaves the module invalid and the
two-conformance case at `E41014`.

> **Corrected 2026-11-28.** The first version of this table said every unread
> resource field was invalid at `None`. The implementer measured otherwise for
> three kinds, and a re-run confirms it: 11 field kinds, read and unread, `None`
> and `Default`, win-x64 and linux-x64. Every **read** field is invalid at both
> levels. Two conformances give `E41014` at both levels even when the resource is
> never read, so Slang's own check goes by type, not by use.

### E5. The #280 defaults and `dyn`

Neither new default changes the answer. `Legacy`, `Slang2025` and `Slang2026`
give the same outcome on every shape; `None` against `Default` differs only for
resource fields that are never read, and only for some field kinds (E4,
corrected 2026-11-28).

The #280 finding that dynamic dispatch without `dyn` still compiles under 2026
matters in one way: without `dyn`, the compiler accepts the opaque member and
goes on to the invalid output. Declaring `dyn interface ISurface` makes Slang
refuse the member at load (`E33080`), under `Legacy` as well as 2026. That is an
opt-in the shader author makes; the wrapper cannot impose it.

### E6. Root cause (read from upstream source, not verified by building Slang)

At tag `v2026.22`, `source/slang/slang-ir-lower-dynamic-dispatch-insts.cpp`:

- `canTypeBeStored` rejects opaque types on targets without bindless resource
  types (CPU, CUDA and Metal are the bindless ones), and `E41014` is emitted from
  `tryCalculateAnyValueSize`.
- `lowerUntaggedUnionType` returns early when `tryGetSinglePayloadType` finds one
  payload type, so a one-type set never reaches that size calculation.
- The any-value marshalling pass (`marshalResourceHandle`) then emits the casts.

This matches the one-versus-two split in E4. It does not explain why some field
kinds are still diagnosed with one conformance; that was not traced. The early
return arrived with shader-slang/slang#12459 (merged 2026-08-15); the
`v2026.14.1` source has no such return. The merge commit is not contained in
`v2026.14.1` and is contained in `v2026.19` (GitHub compare API); this repo moved
directly from the former to the latter in #236. **The source therefore predicts
that the old pin reported `E41014` for this shape and that the silent invalid
output began with that bump. That is unmeasured.** `v2026.23` (2026-11-26)
differs from `v2026.22` in this file and in the marshalling file only by include
paths.

**Not measured:** any Slang version other than `v2026.22`. A run against other
versions was refused by the tool permission classifier and was not retried. In
particular, what `v2026.14.1` emitted for this shape is unknown: the issue-166
spec's E14 records a "valid 1169-word module" from a conformance composite, does
not record a `spirv-val` run, and does not say which implementation it conformed.

Upstream's tests for this diagnostic
(`diagnose-opaque-types-in-impl.slang`,
`diagnose-opaque-buffer-types-in-impl.slang`,
`tests/diagnostics/resource-type-in-dynamic-dispatch.slang`) each have at least
two implementations in play. Tracker searches on 2026-11-28 found no open issue
for the one-implementation case. Nothing was filed.

### E7. Two adjacent reflection gaps the probe found

Neither is caused by the invalid-module defect, and neither is fixed here.

1. **The reflected size of an interface-typed block is 32 bytes whatever the
   conforming types hold.** The emitted block is 16 header bytes plus the largest
   payload. Valid modules, both platforms:

   | Conformance payload | Emitted block | `SlangBufferLayout.Size` |
   |---|---|---|
   | one `float4` (the existing fixture) | 32 | 32 |
   | `float4` + two `uint` (global-array indices) | 40 | 32 |
   | `float4` + `float4*` | 40 | 32 |
   | `float4` + two handles | 48 | 32 |
   | three `float4` | 64 | 32 |
   | `float4` + `float4x4` | 96 | 32 |

   A caller that sizes the uniform buffer from reflection under-allocates for any
   payload above 16 bytes, **including plain data on the shipped route**.
   `Reflection_ConformanceLinkedInterfaceBlock_ReportsUniformBufferOnly`
   (`SlangReflectionTests.cs`) uses the 16-byte payload, so it cannot see this.

   **A shader-side remedy is measured: `[anyValueSize(N)]` on the interface.**
   With a 48-byte payload, both platforms, `None` and `Default`, `Slang2026`,
   byte-identical modules, all passing `spirv-val`:

   | Interface declaration | Conformances | Emitted block | Reflected size |
   |---|---|---|---|
   | plain, or `dyn interface` | one (plain also with two) | 64 | 32 |
   | `[anyValueSize(48)]` | one | 64 | 64 |
   | `[anyValueSize(56)]` | one | 72 | 72 |
   | `[anyValueSize(64)]` | one or two | 80 | 80 |
   | `[anyValueSize(16)]` | one or two | `error[E41019]: type does not fit in size required by interface` | n/a |

   With the attribute, reflection reports `16 + N`, equal to what is emitted, and
   an implementation larger than `N` is refused even with one conformance. The
   attribute also makes Slang refuse opaque members at load (E4, `E33080`).

   > **Corrected 2026-11-28 (E11).** "Reflection reports `16 + N`, equal to what
   > is emitted" holds for the shapes in this table, where the interface value is
   > the whole block. It is **not** true in general: `N` not a multiple of 16, an
   > interface value that does not start on a 16-byte boundary, or a structured
   > element that holds one, can still be reported wrongly with the attribute.
2. **`DescriptorHandle` fields bind a heap reflection does not report.** The
   module declares `__slang_resource_heap` at set 2, bindings 0 (samplers) and 2
   (sampled images or storage buffers). Slang's JSON says
   `"bindlessSpaceIndex": 2`; `SlangReflection` reports only `gSurface`.

   > **Extended 2026-11-28 (E13).** The set is not always 2, and the heap also
   > uses binding 1.

### E8. A check that matches `spirv-val`

Predicate over the module words: **some `OpBitcast` has a result type that is
`OpTypeImage`, `OpTypeSampler`, `OpTypeSampledImage`,
`OpTypeAccelerationStructureKHR`, or an `OpTypePointer` whose storage class is
not `PhysicalStorageBuffer`.**

Applied to all 488 modules on each platform: it matches the 267 that fail
`spirv-val` and none of the 221 that pass. Zero mismatches.

> **Scope, 2026-11-28 (E15).** "Zero mismatches" is a statement about those 488
> modules. A later shape, an `RWStructuredBuffer` whose element struct has an
> interface field, emits invalid SPIR-V through a different instruction
> (`OpCopyLogical`), and this predicate does not match it.

Slang has its own switch: with the environment variable
`SLANG_RUN_SPIRV_VALIDATION=1`, codegen fails with `E99999: Validation of
generated SPIR-V failed`. At `v2026.22` `shouldRunSPIRVValidation`
(`slang-emit.cpp`) turns validation on only from that variable;
`CompilerOptionName.SkipSPIRVValidation` can only turn it off.

### E9. Consumers (LSP `findReferences`)

- `SlangProgram.Spirv(int)`: 13 call sites in `samples/` (HelloRayQuery 1,
  HelloDlaa 2, HelloFrameGen 8, AotSmoke 2), 40 in
  `tests/Ahjo.Vulkan.Slang.Tests`, none in `src/` outside doc comments.
- `AddTypeConformance`: one production caller (`SlangSession.cs:181`) and five
  test call sites. No sample uses a conformance.
- `getEntryPointCode` has one call in the package (`SlangProgram.cs:200`), so
  `Spirv` is the only way SPIR-V leaves it. `PerEntryPointUsage` reflection runs
  code generation through `getEntryPointMetadata` (`SlangReflection.cs:1233`) and
  returns no code.

The project is setup-time only (`src/Ahjo.Vulkan.Slang/CLAUDE.md`, "Allocation
posture"), so no hot path and no benchmark are involved.

### E10. The downstream consumer (the Ahjo engine)

Read on 2026-11-28 without modifying it. That repository is private, so only
aggregate facts are recorded here. The released `v0.18.0` of this package pins
Slang `v2026.22`, so the published package has this defect.

Checked for this spec:

- The engine's only use of type conformances is test code: one conformance, to an
  implementation holding a texture and a sampler. The interfaces its production
  shaders declare are used as generic constraints; none types a block or a global.
- That test shader, compiled with the pinned `slangc` and the conformance, exits
  0 at `-std 2018` and `-std 2026`; `spirv-val --target-env vulkan1.2` rejects
  both outputs on the `OpBitcast` result type, and the E8 predicate matches both.

By code reading, **not run**: two of its tests call `Spirv(0)` on such a program
and assert a non-empty result. Both will throw once the engine takes the guard.
This is release-note material.

Reported by the session that requested this design, **not re-run for this spec**:
the E8 predicate, applied to the 197 modules `slangc` produced from the engine's
235 `.slang` files (`-std 2018`, `glsl_460`; 142 of them contain some
`OpBitcast`), matched none. This is a second false-positive check beside E8, with
no `spirv-val` comparison recorded.

## W0. Widening: the two reflection gaps

**OPEN-1.** `SlangReflection.TryGetBufferLayout` (`SlangReflection.cs:284-300`)
returns sizes and member offsets built from Slang's front-end type layout
(`BuildBufferLayout`, `SlangReflection.cs:1372`; `AppendMembers`, `:1409`). For a
buffer holding an interface-typed value, the emitted SPIR-V can be laid out
differently, silently.

**OPEN-2.** A program that uses `DescriptorHandle` binds a descriptor set that the
reflection walk (`SlangReflection.cs:438`) never visits. `Bindings`,
`DescriptorSetCount` and `SetLayoutSlotCount` (`:198`) do not include it, so a
pipeline layout built from reflection lacks a set the shader uses.

### E11. Interface values in buffers: when reflection disagrees with SPIR-V

Method: a probe built from a `git archive` export of commit `2212589` in a scratch
directory (nothing built in the repository), `v2026.22`, `None` and `Default`.
Reflected offsets and sizes were compared with `OpMemberDecorate`, `ArrayStride`
and the block extent. On win-x64 the widening matrix has 537 shader shapes, 1074
cells and 1068 modules; the linux-x64 figures are at the end of E14.

**Without `[anyValueSize(N)]` there is no single layout to report.** One program,
one `ParameterBlock<Params>` (`ISurface surface; float4 after;`), one 4-byte
conformance:

| Entry point | Emitted offset of `after` |
|---|---|
| reads the block | 32 |
| reads only `after` | 32 |
| also assigns a larger, **unconformed** type to a local of the interface | 144 |

With a 48-byte conformance the first two give 64 and the third stays at 144.
Slang infers the size per code generation from the types that reach it, so two
stages of one pipeline can read one buffer differently. Reflection says 32
throughout.

Wrong reports without the attribute (all modules pass `spirv-val`):

| Shape | Reflected | Emitted |
|---|---|---|
| `ParameterBlock<ISurface>`, `ConstantBuffer<ISurface>`, 48-byte payload | size 32 | 64 |
| struct `{ ISurface surface; float4 after; }` | `after` at 32 | 64 |
| `ISurface surfaces[2]; float4 after;` | `after` at 64 | 128 |
| `StructuredBuffer<ISurface>`, **4-byte** payload | stride 32 | 24 |
| `StructuredBuffer<ISurface>`, 48-byte payload | stride 32 | 64 |

**With the attribute reflection is still wrong in these cases:**

| Condition | Example | Reflected | Emitted |
|---|---|---|---|
| `N` not a multiple of 16, a member aligned below 16 follows | `N = 8`, constant buffer `{ float4; ISurface; int after; }` | `after` at 40 | 48 |
| `N` not a multiple of 8, structured element | `N = 4`, `StructuredBuffer<ISurface>` | stride 20 | 24 |
| interface value not placed on a 16-byte boundary, any `N` | `N = 48`, `{ float before; ISurface surface; float after; }` | `surface` at 4, `after` at 68 | 16, 80 |
| structured element holding one, size not a multiple of 8 | `N = 16`, `{ ISurface s; int after; }` | size 36 | stride 40 |
| nested struct or array element holding one, structured | `Inner { ISurface s; float t; }` then a member | `after` at 36 | 40 |

The cause visible from outside: reflection gives the interface type layout an
alignment of 1 (Slang's JSON dump says `"alignment": 1`) and a size of `16 + N`,
with none of the std140 or std430 padding the backend applies. Control: plain
structured elements with no interface report `Size` equal to `ArrayStride`
(`{float4; int}` 32, `{float2; int}` 16, a nested case 48), so the 36 / 40 row is
specific to interface values and is not #282.

Attribute behaviour measured:

- An implementation larger than `N` fails with `E41019`, **including one that is
  only constructed locally and never conformed** (three variants, `N = 48`). With
  the attribute, all entry points of a program agree.
- `spReflectionType_FindUserAttributeByName(type, "anyValueSize")` finds the
  attribute, including an explicit `16` whose size equals the default.
  `spReflectionType_GetUserAttributeCount` returns `0` for the same type, so the
  count cannot be used.
- The attribute must be on the interface that types the value: declared only on a
  base interface, reflection reports 32 and the block is 64.
- A generic `Wrap<ISurface>` behaves like a plain struct. `dyn` changes nothing.

Upstream: shader-slang/slang#12092 (open) is this defect. A maintainer states it
cannot be fixed in the reflection API, which is front-end only, and that no
post-emit metadata carries the size; another holds that the backend, not
reflection, is wrong. shader-slang/slang#14181 (open) reports the `N < 16`
mismatch. No reflection or metadata call returns the emitted size
(`getPendingDataTypeLayout` and its relatives are removed stubs,
`slang.h:3049-3054`).

Already refused today, unchanged: an explicit `[[vk::push_constant]]` block
containing an interface makes reflection throw at construction ("no global
parameter of category PUSH_CONSTANT_BUFFER").

### E12. A refusal rule, prototyped and scored

Rule: a buffer layout that holds an interface value is reportable only if all of
these hold.

1. Every such interface declares `[anyValueSize(N)]` with `N >= 16` and `N` a
   multiple of 16.
2. Every field on the path from the element to the value sits at a struct-relative
   offset that is a multiple of 16.
3. Every nested struct holding one has a size that is a multiple of 16.
4. Every array whose element holds one has a stride that is a multiple of 16.
5. The element's reported size is a multiple of 8.

Prototyped in the scratch copy. A cell counts as *wrong* when any reflected
member offset differs from any emitted module's, a block is smaller than its
extent, or a structured element's size differs from `ArrayStride`. win-x64,
`Default`:

| Set | Reported, correct | Refused, wrong | Refused, though correct | **Reported, wrong** |
|---|---|---|---|---|
| 400 cells used while writing the rule | 169 | 110 | 65 | **0** |
| 78 held-out cells written after it (13 element shapes x structured / constant buffer x `N` 16, 32, 48) | 66 | 12 | 0 | **0** |

Of the 400, a further 24 are the existing push-constant refusal and 32 have no
module or no buffer to compare. Clause 5 was added after the first scoring found
22 wrong reports (`{ ISurface; int }` structured elements). A multiple of 16 in
clause 5 would refuse correct elements (size 56 against stride 56 in the held-out
set).

The 65 conservative refusals are: an interface without the attribute whose
payload happens to fit what is reported; a block-level `N` that is not a multiple
of 16 where nothing is displaced; and two structured shapes where std430's 8-byte
placement coincides with reflection.

**The rule is a model of Slang's padding.** It is exact on what was measured and
unproven elsewhere.

### E13. The descriptor heap

29 shapes, `None` and `Default`, both platforms.

- `spReflection_getBindlessSpaceIndex` equals the set the heap variables use in
  every shape. It is an unused set chosen by Slang: 2 beside one block, 0 for a
  push-constant-only program, 3 beside three blocks, 1 when set 2 holds an
  explicit binding. It is reported **even when nothing uses a handle**.
- Bindings: samplers 0; combined image samplers 1; **everything else 2** (sampled
  and storage images, uniform and storage texel buffers, uniform buffers, storage
  buffers). A program using several of those puts several descriptor types on
  binding 2 (six in the all-kinds shape). Acceleration-structure handles declare
  no heap variable: the handle bits become the structure with
  `OpConvertUToAccelerationStructureKHR`.
- This is Slang's default, `BindlessDescriptorOptions.VkMutable`
  (`hlsl.meta.slang`, `v2026.22`), which assumes `VK_EXT_mutable_descriptor_type`.
  `BindlessDescriptorOptions.None` exists and is chosen in shader source, by
  overriding `getDescriptorFromHandle`; the compiler options include
  `BindlessSpaceIndex` but no layout choice. `None` was not measured.
- Vulkan requires the layout's descriptor type to match unless it is
  `VK_DESCRIPTOR_TYPE_MUTABLE_EXT`
  (`VUID-VkGraphicsPipelineCreateInfo-layout-07990`, and the compute twin).
  `Ahjo.Vulkan` has no mutable-descriptor support: `DescriptorBinding` carries
  one type (`src/Ahjo.Vulkan/Pipelines/DescriptorBinding.cs:27-40`) and
  `MapBindingType` has no mutable case (`SlangVulkanMapping.cs:15-50`).
- With `spvDescriptorHeapEXT` the module uses the untyped heap built-ins and no
  descriptor set. With `spvBindlessTextureNV` only buffers stay in the heap set.
- A handle constructed from raw `uint2` data, with no handle type declared
  anywhere in the layout, still declares the heap.
- Signals that cannot decide it: the space index (reserved when unused);
  `IBindlessResourceMetadata::usesBindlessResourceHeap` (shader-slang/slang#11436;
  true for acceleration-structure handles and `spvDescriptorHeapEXT`, which bind
  no set); `isParameterLocationUsed` on the heap set (reports every binding from
  the first used one upward).
- Reading the emitted module for variables whose `DescriptorSet` equals the space
  index, and classifying their types, was prototyped in the scratch copy: its
  output matched the disassembly on all 29 shapes at `Default`.

Upstream context: #10439, #9870, #8937, #6952 (heap space and binding behaviour).

### E14. Consumers and checks for the widening

- `TryGetBufferLayout` (LSP `findReferences`): no caller in `src/` or
  `samples/`; 18 test call sites (`SlangBufferLayoutTests` 6,
  `SlangReflectionTests` 11, `SlangResourceConformanceTests` 1). The one sample
  layout query is `TryGetPushConstantLayout` (`samples/AotSmoke/Program.cs:77`).
  No sample shader declares an interface or a descriptor handle.
- Ahjo engine, read-only, aggregates only: its layout queries are in tests, on
  concrete types; no production shader types a buffer with an interface; no
  descriptor handle in its 235 `.slang` files or its C#. Neither change reaches
  it.
- `Ahjo.Vulkan.Slang.Tests` in a scratch copy holding plan steps 1 to 8:
  253 / 253 before, and 253 / 253 with the D5 prototype in place, so the refusal
  stays silent on every existing fixture. The D6 reader is opt-in and no existing
  test calls it; it was exercised only by the probe (the 29 shapes of E13, output
  matching the disassembly).
- `spReflection_getBindlessSpaceIndex` and
  `spReflectionType_FindUserAttributeByName` are not in
  `SlangExportDriftTests`' list.
- The first widening's layout fixtures (17, `None` and `Default`) were run through the
  prototype on both platforms and produced the sizes, refusals and errors the plan
  states.
- D5 and D6 together, both platforms, `None` and `Default`: `[anyValueSize(32)]
  interface ISurface` with a conformed implementation holding `float4`,
  `Texture2D.Handle` and `SamplerState.Handle`. The layout is reported at 48 bytes
  and the emitted block is 48; the heap reader returns (0, `SAMPLER`) and
  (2, `TEXTURE`); the module passes `spirv-val`; the D1 guard stays silent. This
  is the cell behind documenting handles as an alternative.
- Linux (WSL2): all 1074 widening cells were also run on linux-x64 with the
  pinned library, with no difference from win-x64 in outcome or reflection and
  every module byte-identical. The 18 prototype fixtures above (36 cells) also
  match across platforms. The scoring in E12 ran on win-x64 only.

### E15. Further findings, not designed here

1. **`RWStructuredBuffer<S>` where `S` has an interface field emits invalid
   SPIR-V** (`OpCopyLogical`, "Result Type does not logically match the Operand
   type"): every `N` tried, fragment and compute, `None` and `Default`, both
   platforms, no diagnostic. `RWStructuredBuffer<ISurface>`, a read-only
   `StructuredBuffer<S>` and a plain `RWStructuredBuffer` are valid. The D1 guard
   does not match it. Tracker search on 2026-11-28 found no matching issue.
2. **Entry-point `uniform` parameters are not reflected at all**, with or without
   interfaces: `uniform float4` yields a push-constant block in SPIR-V and no
   range in reflection; `uniform Texture2D` yields a binding at set 0 and no set.
   The walk starts from the global scope only.
3. Two interface fields in nested structs fail with `E99997`.

### E16. The second invalid copy (OPEN-5)

The failing instruction is `OpCopyLogical` between types that do not logically
match: the read of an interface field from a read/write element copies the stored
existential value as if it were the concrete type (`%Plain_std430_logical` at
`None`, a `float` at `Default`). A reduced shader compiled with the pinned
`slangc` (`-conformance`, 3 runs, `-O0` and `-O1`) gives an invalid module with
`RWStructuredBuffer<Item>` and a valid one with `StructuredBuffer<Item>`, exit
code 0 both times, with identical hashes on win-x64 and linux-x64.

Twenty-one shapes reach an interface value through writable memory (one and two
conformances). Invalid through this instruction: reading the field from
`RWStructuredBuffer<S>`, from a nested struct in one, and from
`RasterizerOrderedStructuredBuffer<S>`. Valid: reading another member, loading the
whole element, the three write shapes, element copies, a field in an array,
`RWStructuredBuffer<ISurface>` read, write and copy, `RWByteAddressBuffer` load
and store, a read through a pointer, append and consume buffers.

*Added 2026-11-28:* a second family hits the same predicate. An interface value
in a struct nested inside a constant buffer or parameter block, read into a local
and reassigned, gives an invalid module: 24 modules from the pinned `slangc`
(four layouts, three variants including `[anyValueSize(128)]`, `-O0` and `-O1`),
all rejected by `spirv-val`, all matched. Reading the same value without
reassigning it fails inside Slang (`E99997`). The flat field, the same nesting in
a `StructuredBuffer`, and the concrete-type controls are valid. These modules were
not in the corpus below, because a refused module is never written out.

Predicate: **an `OpCopyLogical` whose result type is not a struct or array, or
whose operand type is known and is identical to or does not logically match the
result type.** Two different types logically match only if both are arrays of
equal constant length, or both structs with the same number of members, and each
element or member pair is **the same type id** or itself logically matches. Any
other pair of different type ids does not match.

*Correction, 2026-11-28:* this entry first said "same opcode" for the leaf case,
which would let `struct {int}` match `struct {uint}`. `spirv-val` rejects that
copy (hand-written module). The scoring script used for the table below, and the
implemented scanner, compare leaf type ids, so the figures stand. Scored with `spirv-val` over
every module the probe rounds had produced before the plan's own sources were run,
1366 unique:

| `spirv-val` | D1 cast rule | copy rule | Modules |
|---|---|---|---|
| valid | no | no | 1223 |
| invalid | yes | no | 89 |
| invalid | no | yes | 40 |
| invalid | no | no | 14 (E20) |

No valid module is matched. All 669 `OpCopyLogical` instructions in them take an
operand defined by `OpLoad`. Hundreds of valid modules contain `OpCopyLogical`, and a test on the
result type alone misses the struct-to-struct copies emitted at `None`.

### E17. Generating code during reflection (OPEN-7)

This section is why D8 is not shipped. Its crashes and hang also bound D10, which
generates code from `Spirv`.

Prototyped in the scratch copy: `SlangReflection` generates every entry point.

| Failure policy | `Ahjo.Vulkan.Slang.Tests` |
|---|---|
| let the codegen exception leave `Reflection` | 247 / 253: `Compile_WithoutTypeConformance_LinksThenFailsAtSpirv` and the five `Spirv_SingleResourceConformance_RefusesTheInvalidModule` rows fail |
| catch it per entry point; `Spirv` still throws | 253 / 253 |

There is no front-end test that would avoid generating: the heap set index is
reserved in every program, and E13 has a heap with no handle type in the layout.

Cost, win-x64, the 11 `.slang` shaders under `samples/`, median of 10: reflection
alone takes at most 0.04 ms; generating all entry points takes 1.5 to 17 ms. A
caller that also calls `Spirv` for every entry point pays nothing extra if the
result is cached. A caller that only reflects pays all of it.

**The cost that is not time.** Code generation can take the process down, and
reflection would inherit that:

- a zero-argument `abort()` (`CLAUDE.md`, "Boundaries"; shader-slang/slang#13166),
  from the project record, not re-run here;
- an entry-point `uniform` array of an interface type segfaults inside
  `getEntryPointCode`, every `N` and none, both platforms (the same shape with a
  concrete struct is valid);
- writing an interface field through a pointer never returns on linux-x64 (killed
  at 40 to 60 s, `None` and `Default`); win-x64 returns an invalid module.

Today each of these affects only a caller that asks for that code.

### E18. Entry-point `uniform` parameters (OPEN-6)

Measured against `OpDecorate` with a probe dumping
`spReflectionEntryPoint_getVarLayout` (about 60 shapes, `None` and `Default`).

- The entry scope is a struct, or a `CONSTANT_BUFFER` wrapper when it has
  ordinary data; the wrapper's category list then includes
  `PUSH_CONSTANT_BUFFER` and the data is one push-constant block per entry point,
  **every one at offset 0**.
- A resource's binding is the scope's `DESCRIPTOR_TABLE_SLOT` offset plus the
  range's index offset; its set is the range's space, with rule 9's correction
  needed here too (an explicit space on a `ConstantBuffer<T>` parameter).
- A `ParameterBlock` parameter's set is the scope's
  `SUB_ELEMENT_REGISTER_SPACE` offset plus the sub-object offset.
- **Slang adds the entry scope's slot offset to every listed binding inside such
  a block, at every depth, but not to the block's implicit buffer at 0.** Three
  globals plus one entry texture put the block's textures at 4 and 5, not 1 and 2.
- Varying parameters own binding ranges. Both binding-range passes
  (`CollectSpaceCorrections`, `CollectBindingRangeFacts`) must skip
  `VARYING_INPUT` / `VARYING_OUTPUT`, or names and spaces are transplanted.
- `[[vk::push_constant]]` on an entry parameter becomes a uniform buffer.
- A global push block plus entry data in the same stage fails with `E39033`; in
  another stage it compiles, and both blocks start at offset 0.

Prototype of that walk in the scratch copy, scored on 63 shapes (126 cells):
104 match on every `(set, binding)`, type, name and push size; 20 are refused
because the program has more than one push block; 2 report a push block too small
(an interface member off a 16-byte boundary, which D5's clauses catch). Push
member offsets: 66 of 68 blocks match, the same 2 excepted.

Held-out push-constant cells for D5 (14 shapes holding an interface, five
attribute settings, written for this round), clauses 1 to 5: 36 reported correct,
48 refused and wrong, 46 refused though correct, **0 reported wrong**. Twelve of
the conservative refusals are clause 5 alone, which is a structured-stride clause;
without it for push blocks the figures are 48 / 48 / 34 / 0. Five further cells
are the E17 segfault.

Heap placement beside entry resources: in 9 shapes mixing entry-point textures,
blocks and explicit sets with handles, Slang put the heap in a set holding no
reflected binding every time.

### E19. Stages disagreeing on a layout (OPEN-8)

| Option | `Ahjo.Vulkan.Slang.Tests` |
|---|---|
| broad: `Spirv` refuses any program with an unannotated interface in a buffer | 239 / 253 (the conformance and #255 tests fail) |
| narrow: `Spirv` generates every entry point and refuses entries whose blocks disagree | 253 / 253, with the comparison prototyped |

The narrow comparison: for each descriptor-bound block with the same
`(set, binding)` and variable name in two modules, every member path present in
both must have the same offset and array stride. Over the corpus it refused
exactly the entry points of the divergent unannotated programs (the block's three
users; the entry point that does not touch it still emits), nothing in the same
program with `[anyValueSize(128)]`, and nothing in 168 entry-point, heap and copy
cells. Push blocks are excluded: D9 owns them. A block that is *only* the
interface differs in extent but in no offset, so it is not refused; D5 already
refuses to size it. A `StructuredBuffer<ISurface>` differs in stride and is.

*Correction, 2026-11-28:* the narrow comparison keyed on
`(set, binding, variable name)` refuses valid programs, which none of the cells
above exercised. See E23; D10 is redesigned.

### E20. Invalid output no designed check catches (listed, not designed)

All interface-related except where said; none is detected by D1 or D11.

1. A block holding an interface field copied from a `ParameterBlock` into a local
   and then modified: invalid, one or two conformances; the concrete-type control
   is valid. **Likely common in material code.**
2. A `groupshared` struct with an interface field: invalid; control valid.
3. Writing an interface field through a pointer: invalid on win-x64, never
   returns on linux-x64.
4. A resource-carrying implementation read from an interface field of an
   `RWStructuredBuffer`: invalid (`OpImageFetch` on a non-image), with no opaque
   `OpBitcast` and no mismatched `OpCopyLogical` (at `None` it holds a copy that
   logically matches), so neither check fires.
5. Entry-point `uniform` array of an interface: segfault.
6. Not interface-related: writing through a pointer to a concrete struct fails
   `--target-env vulkan1.2` on a layout (straddle) rule.
7. Also seen: an interface field in a struct nested in a constant buffer or
   parameter block gives `E99997` when read, even with `[anyValueSize]` (E16), as
   do two such fields in nested structs; an interface in a loose global gives
   `E99997` ("Unexpected context type for parameter info retrieval") for an entry
   point that reads it directly; an explicit push block holding an interface makes
   reflection throw a misleading message.

*Added 2026-11-29 (E30, E31, E25), measured on win-x64 and, for item 8, on both
platforms:*

8. A buffer struct holding an array of an interface (`IFoo two[2]`): reading an
   element of that array through a read-only `StructuredBuffer` **crashes inside
   `getEntryPointCode`** (E31).
9. A specialization-constant-sized array inside a buffer: invalid, and reading
   reflection for it throws or aborts the process (E30). Element reads and
   whole-struct loads are handed out; the copies that were measured are refused
   by the D11 check.
10. Two `ParameterBlock`s bound to one explicit set: the second block's
    descriptors lose their decorations, so the module is invalid (E25).

Each round of probing has found another family. The predicates in D1 and D11 are
not, and cannot become, SPIR-V validation.

### E21. Consumers and checks for the second widening

- The pieces were first prototyped separately. E22 replaces those results with
  the combination that ships.
- Platforms: entry-point and memory probes, 220 shared cells, identical except the
  two pointer-write cells (E17); the prototype entry walk, 126 cells identical;
  heap and push cells, 153 identical, 150 modules byte-identical, and the same
  five segfaults.
- Ahjo engine, read-only, aggregates only: no entry-point `uniform` parameter, no
  zero-argument `abort()`, no read/write buffer of an interface, no descriptor
  handle, no interface-typed block in production shaders. Outside tests it reads
  no Slang reflection and calls `Spirv` at 3 sites. Two of the sites read both
  entry points their request names, so D10 generates nothing extra there. The
  third names none and reads the first; whether its modules hold more than one was
  not established.
- Export drift list: `spReflection_getBindlessSpaceIndex`,
  `spReflectionType_FindUserAttributeByName`,
  `spReflectionEntryPoint_getVarLayout`,
  `spReflectionTypeLayout_GetCategoryCount` and
  `spReflectionTypeLayout_GetCategoryByIndex` are new calls to check against it.

### E22. The shipped combination, prototyped as a whole

*Correction, 2026-11-28:* these figures are evidence about the prototype, not
about the plan or the implementation, and they did not show that the stage
comparison was sound (E23). E24 gives results from the implemented code with the
revised comparison.

Scratch copy of the branch at the commit holding steps 1 to 8. D5, D6 (opt-in),
D9, D10 and D11 written as the plan states them, with no switches, plus the plan's
new tests. win-x64, pinned Slang. Build: no warnings.

| Check | Result |
|---|---|
| `Ahjo.Vulkan.Slang.Tests` at that commit | 253 / 253 |
| existing tests, library changed | 253 / 253, no test edited |
| existing and new tests | 323 / 323 |
| 11 sample shaders, reflection and module hashes (25 modules), before and after | identical |
| C# copy scanner against the E16 script rule, 1392 unique modules | 0 verdicts differ; 42 flagged by each; 0 valid modules flagged |
| 480 probe entry points that linked | 12 copy refusals (read, nested, rasterizer-ordered); 6 stage refusals, all from the divergent program of E19; 2 of Slang's `E39033`; 14 invalid modules handed out, all E20.1 to E20.3 and E20.6; 446 valid modules handed out |
| the five per-entry-point layout programs of E11 and E19, `None` and `Default` | every entry point that declares the block refused, the one that does not still emitted; all emitted with `[anyValueSize(128)]` |
| held-out push cells (E18), clauses 1 to 4 | 48 reported correct, 48 refused and wrong, 34 refused though correct, 0 reported wrong; the 5 segfaults of E20.5 |
| entry-scope cells (126) | no reflected value that is given out disagrees with the module; the push members throw in 20 (9 shapes with several blocks, 1 refused by D5); 2 are Slang's `E39033` |
| entry uniforms in mesh, task, geometry, hull, domain and further compute shapes (24 cells) | all match |
| opt-in heap on 9 programs mixing entry resources and handles, and 5 others | set never collided with a reflected set |

Three things the whole-combination run settled or added:

- D9 puts entry-point bindings into `Bindings`; D6's refusal of a heap set that
  is also a reflected set never fired.
- D10 does not change what D6 answers: the heap is read from cached modules, so it
  is reported for a program in which `Spirv` refuses some entry points for
  disagreeing. It throws only for a recorded code-generation failure, and does so
  even when the program has no handle, because it cannot know that without code.
- The package rejects every ray-tracing stage when linking (no `ShaderStages`
  equivalent), so D9 covers graphics and compute stages. In those, an entry scope
  that is a constant buffer was always a push block; D9 refuses any other, which
  no probed shape produced.

Not covered by this prototype: linux-x64 (the earlier probes and piecewise
prototypes matched there, E21; the stage comparison and the C# copy scanner were
not run there), the export drift list (not run), and D6's set-collision throw,
which nothing reaches.

### E23. The stage comparison refused valid programs

Found on the implementation (plan steps 9 to 18) and reproduced from a scratch
copy of it. All modules involved pass `spirv-val`.

- **Descriptor handles.** Buffer and constant-buffer handles are read through
  variables named `__slang_resource_heap`, all at binding 2 of the bindless set,
  with whatever element type each use needs. Two entry points using different
  handle types were both refused, with a message blaming `[anyValueSize]`, while
  `TryGetBindlessHeap` answered. A module using two types declares **two
  variables with one key**, and the reader kept whichever came last.
- **Raw byte buffers.** A `ByteAddressBuffer` is one declaration that Slang
  gives a different element type in each module, by the width of the loads. Two
  entry points loading `float4` and `uint` were refused.
- **Shared slots.** Two declarations bound to one `(set, binding)` under one
  name, here a pair of entry-point parameters, were refused.

**Why E19 and E22 saw none of this.** The prototype matched the plan; the cells
never mixed handle types. Of 4310 groups of probe modules (one program at one
optimization level), 218 declare a heap variable and 39 declare a buffer one,
**all 39 in programs with a single entry point**. The 11 groups with a heap and
several entry points use only texture and sampler handles, which are
`UniformConstant` variables the comparison never read. The unit test that mixes
handles and a refusal also samples a texture.

**Candidates**, run as code over 56 programs whose entry points all generate, at
`None` and `Default`: 35 that must emit and 21 in which one declaration is
generated two ways. Verdicts were the same at both levels.

| Key | Valid programs refused | Disagreements not refused |
|---|---|---|
| implemented: `(set, binding, name)`, every block | 19 | 0 |
| (a) the same, leaving out the bindless set | 6 | 1 |
| (b) the same, only slots reflection reports | 6 | 2 |
| (c) the same, only slots of global declarations | 4 | 2 |
| reported slots holding an interface, keyed with the name | 1 | 3 |
| **(e) slot with one reported declaration, holding an interface** | **0** | 4 |
| (f) slot with one reported declaration that has a buffer layout | 0 | 4 |

(a), (b) and (c) do not survive raw byte buffers. (e) and (f) gave identical
verdicts on every program, here and on 442 earlier probe cells, where every
candidate refused the same five divergent programs. One of the four that (e) and
(f) miss, two global push blocks, is missed only because reflection refuses such
a program; the implemented form of (e) does not go through that refusal (E24).

Excluded from the table, because one of their entry points yields no module, so
there is nothing to compare: an interface in a loose global (Slang, `E99997`); an
interface in a struct nested in a block (one entry point `E99997`, the other
refused by D11, rightly: E16); and a structured-buffer handle of an interface
(Slang, `E33180`).

### E24. The revised comparison, implemented in a scratch copy

D10 as now specified, written on a copy of the branch holding plan steps 1 to 18
and 20.

| Check | Result |
|---|---|
| `Ahjo.Vulkan.Slang.Tests`, before | 332 / 332 |
| after (comparison, shared walk helper, copy message), no existing test edited except one added unit-test row | 371 / 371, no build warnings |
| the candidate fixtures through the public surface, against candidate (e) | identical except two global push blocks, now refused |
| of the 35 programs that must emit | none refused |
| disagreements not refused | 3: through a descriptor handle; two declarations on one slot (2 programs) |
| 442 probe cells, against candidate (e) | identical |
| linux-x64, same fixtures | verdicts and module hashes identical to win-x64 |
| linux-x64, probe corpus without the pointer-write programs that hang (E17) | identical |
| 11 sample shaders, reflection and module hashes, before and after | identical |
| implemented copy scanner against the E16 script rule, 1576 modules | 0 verdicts differ, no valid module flagged |

The five differences between the first prototype and the plan, checked against
the implementation: the copy scanner's leaf rule (identical type ids; E16
corrected, code unchanged); the probe-only `InternalsVisibleTo` and placeholder
exception text (not carried over, correctly); `MapBindings(heap, …)` taking over
another method's doc comment (did not happen); a metadata query for fixed-stage
bindings (the implementation skips it, as planned); the entry push range built on
the first block (the implementation builds it only when there is exactly one, as
planned).

## Decision

**The output is invalid, so the fixture does not become a plain regression test.
Keep `AddTypeConformance`, refuse the invalid module where it would leave the
package, and document the restriction.**

- **D1. Post-codegen guard in `SlangProgram.Spirv(int)`.** After
  `getEntryPointCode` succeeds and before the blob is cached, apply the E8
  predicate. On a match, release the blob and throw `SlangCompilationException`
  naming the instruction, the known cause and the alternatives; `Diagnostics`
  keeps whatever Slang said. The guard is unconditional: such a bitcast is invalid
  wherever it came from. No public API changes. This is the same place and the
  same exception type as the `E50100` refusal, which `README.md` already explains
  as deliberate. A post-emit check is possible here because no cell on either
  platform crashed; the pre-flight requirement attached to `specialize()`
  (issue-166 spec D9) comes from a SIGSEGV that this path does not have. It is a
  behaviour change a consumer can observe, so the release notes name it (E10).
- **D2. Documented restriction.** An implementation that holds resources is not
  supported behind an interface-typed value. Supported alternatives, all
  measured: a concrete type; a link-time type (`extern struct` / `export
  struct`); indices into global arrays (subject to E7.1). `dyn interface` is the
  shader-side way to fail at load. `[anyValueSize(N)]` does the same and also
  makes the reflected block size exact (E7.1), so it is the recommended
  declaration for an interface used in a buffer.
  `SLANG_RUN_SPIRV_VALIDATION=1` is documented as a diagnostic aid. The three
  false statements are corrected, and the issue-166 spec's E14 and D9 get a dated
  correction note.
- **D3. Keep the fixtures as tests** pinning Slang's split (guard versus
  `E41014` versus `E33080`), the guard's silence on valid modules, and binding
  agreement on the alternatives. When a Slang bump diagnoses the one-conformance
  case itself, the test expecting the guard's message fails: that is the signal
  to retire the guard.
- **D4. Native repro under `docs/upstream/`** (a `.slang` file and `slangc`
  commands), not filed.

The guard recognises one defect, not SPIR-V validity in general. It matched every
failure in 488 modules; a different invalid shape would still pass through it.

### Why not the alternatives

- **Keep the fixture as a passing regression test:** 267 of the measured modules
  are invalid on both shipped RIDs.
- **Documentation only:** the call succeeds and hands the driver an invalid
  module, and nothing a caller can query reveals it.
- **A guard in `Link` that refuses conforming types with resource fields:** it
  would refuse programs that emit valid SPIR-V (unused conformances, unread
  resources at `Default`), and it would have to reimplement Slang's opaque-type
  classification, including the pointer and handle exceptions, over reflection.
- **Require two or more conformances so Slang diagnoses:** one plain-data
  conformance is valid and is the shape the existing tests ship.
- **Set `SLANG_RUN_SPIRV_VALIDATION=1` from the wrapper:** a library would be
  mutating process-wide environment for every Slang user in the process to get a
  check that has no per-session option.
- **Ship a SPIR-V validator:** no validator API is bound or exposed by this
  package, and adding one is a native-surface change far larger than the defect.
- **Remove `AddTypeConformance`:** plain-data conformances emit valid SPIR-V.
- **Wait for or bump Slang:** the relevant source is unchanged in `v2026.23`.

### D5. OPEN-1: refuse the layouts reflection cannot report

`TryGetBufferLayout` throws `NotSupportedException` for a buffer that holds an
interface value and does not satisfy E12's five clauses. The check reads only the
front-end layout, runs while reflection is built, and generates no code. The
message names the interface, the failed clause and the fix. Every binding is
still reported, so one such buffer does not make a program unreflectable (#176).
Layouts that pass are reported as today, and are exact on the measured shapes.

This is a behaviour change on the shipped plain-data route: an interface without
the attribute now throws even where the old numbers happened to be right. E11's
per-entry-point result is why no condition can rescue the unannotated case.

An internal accessor returns the unchecked layout so tests can show which
refusals are wrong reports. When shader-slang/slang#12092 or #14181 is fixed,
those precondition assertions fail, which is the signal to revisit the rule.

Why not:

- **Report the emitted size from the conforming types:** it would reimplement
  Slang's size inference and padding, and there is no one answer per program.
- **Report it from the emitted SPIR-V:** the same program holds several layouts
  without the attribute, and reflection would have to generate code and rebuild
  offsets from the module.
- **Refuse in `Spirv`:** it fires after the caller has sized the buffer, and
  rejects programs that never query a layout.
- **Refuse the whole reflection:** loses bindings that are correct (#176).
- **Return `false` from `TryGetBufferLayout`:** indistinguishable from "this
  binding is not a buffer".
- **Require only the attribute:** E11's second table stays wrong.
- **Document only:** the wrong offsets are silent.

### D6. OPEN-2: report the heap from the emitted module

> **Withdrawn, 2026-11-29 (D15).** The heap API leaves PR #285 and moves to
> #287. The text below is the record of what was designed.

> **2026-11-28.** Shipped as first approved. A rework that merged the heap into
> default reflection was proposed with D8 and dropped with it. One change from the
> approved text: the modules come from D10's cached generation pass, not from
> `Spirv`. So this member answers for a program in which `Spirv` refuses entry
> points for disagreeing layouts, and throws only for a recorded code-generation
> failure.

A new member, `SlangReflection.TryGetBindlessHeap`, generates code for every entry
point and reads the heap variables out of the SPIR-V: the set, and for each
binding the descriptor types present and the stages that declare them. It returns
`false` when no emitted module declares a variable in the heap set. The result
type is separate from `SlangDescriptorBinding`, so it cannot be passed to the
existing mapper by mistake. `SlangVulkanMapping.MapBindings(heap, capacity)` maps
it and **refuses a binding that holds more than one descriptor type**, naming
`VK_EXT_mutable_descriptor_type`. Reflection reports, the mapper refuses: the
split this package already uses for unbounded arrays and matrix vertex inputs.

`Bindings`, `DescriptorSetCount` and `SetLayoutSlotCount` are unchanged, so the
heap is reported only to a caller who asks (OPEN-7). The documentation says to
ask, and that the pipeline layout needs `max(SetLayoutSlotCount, heap.Set + 1)`
slots. With D6 in place, descriptor handles can be documented as a way to give an
implementation resources, subject to D5's `N` (a handle is 8 bytes).

Why not:

- **Refuse in `Spirv`** any module that declares the heap: smaller, and nothing
  known uses handles today, but it turns valid modules, usable by a caller who
  owns its bindless layout, into errors.
- **Add the heap to `Bindings` / `DescriptorSetCount`:** default reflection would
  have to generate code (it works today without a conformance), and a binding with
  six types has no `SlangDescriptorBinding` form.
- **Report only the set index:** it is reserved even when unused and says nothing
  about types.
- **Use Slang's usage metadata:** wrong for two shapes and useless per binding
  (E13).
- **Predict bindings from declared handle types:** misses handles built from raw
  data, and a shader can override the layout.
- **Add mutable descriptor support:** a change to `Ahjo.Vulkan`, outside this
  package's boundary and this issue.
- **Document only:** the human asked for it to be fixed.

### D7. Corrections to the shipped text

The package README and `CLAUDE.md` written in step 7 state the E7.1 remedy too
broadly and say the heap is unreported. The plan corrects the first at once
(step 9) and rewrites both (step 19): the new reflection rules, the generated
modules the package refuses, what it does not detect, and the guard's retirement
note (E4's correction shows both halves of the unread-field test depend on
Slang's check going by type).

### D8. OPEN-7: code generation during reflection (not shipped)

The design considered: default reflection generates every entry point so the heap
appears among the ordinary sets, and swallows generation failures. **Rejected,
2026-11-28.** It would turn every `Reflection` into a code-generating call and
expose it to the crashes and the hang of E17, to save one explicit call for a
result D6's opt-in member already gives. Throwing from reflection instead would
break the reflect-first contract (6 tests).

### D9. OPEN-6: reflect the entry-point scopes

The reflection walk visits each entry point's scope with the E18 rules, including
Slang's slot offset inside parameter blocks, which is reproduced because the
driver sees it. Those bindings carry their own entry point's stage in both
attribution modes. A scope that is a constant buffer but not a push block is
refused (E22). A binding or space offset of the scope that is one of Slang's
sentinels throws from the walk, as the package's other offsets do (`CLAUDE.md`,
reflection rule 5); no fixture produces one.

Push constants: a program with exactly one block (global, or one entry point's
data) reports it, with that entry point's stage for the latter. A program with
more than one block that reflection can see but cannot express (two entry points
with data, or entry data beside a global block) makes `PushConstantRanges` and
`TryGetPushConstantLayout` throw when read; bindings stay reported. The reason is
not a missing number: every block starts at byte 0, so no `vkCmdPushConstants`
can give stages different values. Identical blocks in two stages are refused too,
though they could be merged. The existing construction-time refusal for two global
blocks is unchanged.

**D5 applies to push blocks, without clause 5.** A refused push layout makes both
push members throw, because `Size` goes straight into `VkPushConstantRange` and
was measured too small. Clause 5 is dropped there because it is about structured
stride and only ever refused correct push blocks.

Why not: **refuse any program with entry-point uniforms** is small and safe, but
the human asked for them to be supported. **Report one range per entry point at
offset 0** is legal Vulkan that cannot be fed. **Derive bindings from the emitted
module** loses names and array counts.

### D10. OPEN-8: refuse stages that disagree

> **Withdrawn, 2026-11-29 (D14).** The comparison and the forced generation of
> every entry point leave PR #285 and move to #286. The text below is the record
> of what was designed.

*Redesigned 2026-11-28 (E23). Awaiting sign-off.*

The first `Spirv` call generates every entry point. Two modules are then compared
only at the **comparable slots**: a `(set, binding)` at which the scope walk
finds **exactly one declaration, and that declaration's buffer holds an interface
value**. That is the one cause of one declaration having two layouts that has
been measured. At such a slot, every member path present in both modules must
have the same offset and array stride. A slot at which a module declares more
than one buffer variable is not compared, whatever their order. Names are no
longer part of the key. Every entry point in a conflict throws, with the message
unchanged: its stated cause is now the only thing that can trigger it. Others
still emit.

The walk used is reflection's own, run without the push-constant and
stage-attribution steps, so a program whose push blocks reflection refuses is
still compared. A program the walk itself refuses is not compared. Nothing is
walked unless two modules were generated.

It works with D5: D5 stops a wrong number leaving reflection; D10 stops one
program shipping two layouts.

**Not compared**, so such a program is handed out:

- a block reached through a descriptor handle, interface or not. The comparison
  as first implemented refused the measured case of this;
- a slot shared by two declarations, even if both hold interfaces;
- a difference in a buffer holding no interface value (none is known);
- a program whose scope walk throws (unresolved offsets, over-deep nesting);
- blocks differing only in extent (D5 refuses to size them), push blocks (D9),
  memory reached through a pointer, and **separately linked programs**.

**Cost, accepted.** A caller asking for one entry point pays for all, and a crash
or hang in any of them (E17) takes that call down.

Why not:

- **Leave out the bindless set** (a), **compare only reported slots** (b) or
  **only global ones** (c): each still refuses raw byte buffers.
- **Match by variable name among interface slots:** refuses two same-named
  declarations that share a slot, and needs the name to survive in the module.
- **Any slot with one declaration and a buffer layout** (f): the same verdicts on
  everything measured and one condition fewer. Not chosen because heap and byte
  buffers were both valid differences nobody predicted; limited to interface
  values, a third could only be refused on a buffer that holds one, and the
  message stays true.
- **Resolve handle types to compare the heap too:** the heap has one variable per
  use type under one name, so a declaration cannot be told apart in the module.
- **Drop the check to a follow-up:** unnecessary, since (e) is a one-sentence rule
  with no valid program refused in 35 tried. It remains open to the human; it
  would also remove the forced generation of every entry point.
- **The broad refusal** (any unannotated interface) breaks 14 tests and the
  shipped plain-data route.
- **Comparing only the modules generated so far** hands out the first of a
  disagreeing pair, and which one that is depends on call order.

### D11. OPEN-5: refuse the invalid copy

A second scanner applies the E16 predicate after D1's, in the same place. D1's
scanner is not widened. An operand type the scanner cannot determine is not
flagged. A repro goes under `docs/upstream/`; nothing is filed.

This **refuses** the shape; the package cannot make Slang generate it correctly.
The message names both measured causes (E16).

Why not: **a front-end refusal of `RWStructuredBuffer<S>` with an interface
field** refuses eight measured valid shapes to catch three. **Keying on
`OpCopyLogical`** rejects hundreds of valid modules. **SPIR-V validation** is the
only thing that would cover E20; it is the follow-up named under "Decided items".

## Revision 2, 2026-11-29: after the review of PR #285

Evidence in this section: Slang `v2026.22`, `spirv-val` from SPIRV-Tools
`v2026.4` (`--target-env vulkan1.2`), probes against the PR head (`1182d6a`),
against `main` where stated, and against a scratch copy holding the revision.
win-x64 unless stated. Line numbers are those of `1182d6a`.

### Problem (review findings)

1. `Bindings` can hold two entries with one `(set, binding)`, and `MapBindings`
   (`SlangVulkanMapping.cs:307-325`, `:370-394`) passes both on, which is an
   invalid set layout (`VUID-VkDescriptorSetLayoutCreateInfo-binding-00279`).
   Facts are keyed by `(set, slot)` and the last write wins
   (`SlangReflection.cs:1397`, stamped at `:1831`), so one declaration also loses
   its name. Buffer layouts are first-wins (`:1512-1522`), so name and layout can
   come from different declarations.
2. The stage comparison makes one entry point's code generation depend on all
   others (`SlangProgram.cs:242`, `:391-450`; #286).
3. The heap API reports a layout `Ahjo.Vulkan` usually cannot build (#287).
4. `MapPushConstantRange` copies the reflected size
   (`SlangVulkanMapping.cs:268-276`); the copy check refuses two arrays sharing a
   length id unless the id is a plain constant
   (`Internal/SlangMismatchedCopy.cs:183-189`); resources inside a
   `ConstantBuffer<T>` are reported without a name; and a failing
   `getEntryPointCode` that returns a blob leaks it (`SlangProgram.cs:315-337`).
5. `docs/upstream/slang-rwstructuredbuffer-interface-copy.md` removes the copy
   check on one of its two defect families, and omits the second family's tests.

### E25. Declarations that share a binding

54 programs, `None` and `Default`, on the PR head.

- **Slang reports nothing** for overlapping explicit bindings. The only warnings
  seen were unrelated.
- Every declaration has its own binding range and its own descriptor range
  `(s, r)`, also when the slots collide. So a declaration's facts can be attached
  to it, and nothing needs the `(set, slot)` join.
- `spReflectionType` pointers of the buffer element identify the type within one
  linked program: equal for one struct reached from a global and an entry-point
  scope, and from two modules importing it; different for two specializations of
  one generic (both named `Wrap`), for two structs of equal layout, and for
  same-named structs declared in two modules. Names do not identify it.
- Layout alone does not either: `Wrap<float4>` and `Wrap<uint4>` report the same
  members. Type alone does not: `ConstantBuffer<P>` and
  `ConstantBuffer<P, ScalarDataLayout>` share the type and differ in layout.
- Two `ParameterBlock`s bound to one explicit set emit invalid SPIR-V (the second
  block's descriptors lack `DescriptorSet`), with and without resources, at both
  levels. Entry-point blocks on one explicit set in two stages are valid.

What D12 does with each shape (E34 has the validation-layer run):

| Declarations at one `(set, binding)` | Reflection | `MapBindings` |
|---|---|---|
| one buffer type on two entry points, equal or different names; global and global; global and entry point; one imported struct from two modules; one generic with equal arguments | one entry | one binding |
| entry-point `ParameterBlock` on an explicit set in two stages | one entry each | one binding each |
| unbounded texture arrays of different element types or dimensions; typed buffers of different element types; combined samplers; byte-address buffers; acceleration structures; storage images of different formats | one entry | one binding |
| structured buffers (read-only or read/write) of different element types, including `float4` and `uint4` | separate entries | one `STORAGE_BUFFER` binding |
| `ByteAddressBuffer` and `StructuredBuffer<A>` | separate | one `STORAGE_BUFFER` |
| `StructuredBuffer<A>` and `RWStructuredBuffer<A>` (two Slang types) | separate | one `STORAGE_BUFFER` |
| constant buffers of different types, twin structs, generics with different arguments, one type under two data layouts, same-named structs of two modules | separate | one `UNIFORM_BUFFER` |
| arrays of one type with different counts | separate | one binding, the larger count |
| two compute kernels, each with its own global buffer at one binding | separate | one binding |
| `Texture2D` and `SamplerState` (the combined-image-sampler idiom) | separate | **refused**: a combined image sampler would serve, a type neither declaration has |
| `Texture2D` and `RWTexture2D`; a uniform buffer and a texture | separate | **refused**: no one non-mutable type exists |

A descriptor set layout lists one type per binding, and the pipeline requirements
are per shader variable: the type must match (`…-layout-07990`), the count must
be at least the array's length (`…-layout-07991`) and the stage must be listed
(`…-layout-07988`).

On the PR head every shared slot, including each row above that D12 now maps,
reaches `MapBindings` as two bindings, an invalid layout.

### E26. Rule 9 misses a `ConstantBuffer` inside a `ConstantBuffer`

On `main` and on the PR head: with `[[vk::binding(0, 3)]] ConstantBuffer<N> n;`
and `struct N { ConstantBuffer<Foo> inner; float4 z; };`, SPIR-V puts `inner` at
(3, 1) and reflection reports it at **(0, 1)**. The same on an entry-point
parameter, inside a struct, in an array, at two and three levels, and in two
sets at once. Inside a `ParameterBlock` it is right.

The cause: the declaration's binding range owns several descriptor ranges of the
space-0 record (`spReflectionTypeLayout_getBindingRangeDescriptorRangeCount`),
and `CollectSpaceCorrections` corrects only the first
(`SlangReflection.cs:1269-1286`). Correcting all of them matched `OpDecorate` in
every shape.

**This interacts with D12.** With `[[vk::binding(1, 0)]] ConstantBuffer<Foo> real;`
beside `n`, the misplaced `inner` lands on `real` with the same type, count and
element: merging would fold them and set 3 binding 1 would vanish without a
trace. A rule-9 miss of this shape is visible today only as a duplicate. After
D13 no measured shape produces one; an unmeasured miss would be merged silently,
by reflection when everything matches and by `MapBindings` when only the
descriptor type does. That is the cost of merging.

### E27. Names inside a `ConstantBuffer`

Wider than reported, and also on `main`:

- every resource after the first, in any `ConstantBuffer<T>`, **global or
  entry-point**, has an empty name; so has a buffer nested in it, which also has
  no layout and no image format;
- when `T` has no ordinary data, the first resource takes the buffer's name.

The element's own binding ranges name them. Their binding offsets are relative to
the buffer, and `buffer slot + offset` matched in every shape, including Slang's
entry-scope shift (E18).

A binding range that owns **no** descriptor range still reports `(s, r)` indices,
which are another declaration's (a push block holding only a
specialization-sized array). Its facts must not be read, and walking its element
throws from Slang. The prototype first missed this and reflection began to throw
where it had answered.

### E28. What remains without the stage comparison

LSP `findReferences`: `GenerateAll` has two callers (the heap reader,
`SlangReflection.cs:577`, and `Spirv`, `SlangProgram.cs:242`) and one test
(`SlangGenerationTests.cs:212`); `TryGetModule` has the heap reader, `Spirv`,
`FindLayoutConflicts` and one test (`:292`). After D14 and D15 neither has a
reason to exist.

Without a failure cache, four consecutive `Spirv` calls gave identical `Message`
and `Diagnostics` for `E50100`, `E41014`, `E99997` and `E39033`; the package's
own refusals are covered by a test. The cache existed only for the shared pass.

### E29. Push-constant sizes

Reflected range and layout sizes of **2** (one `uint16_t` entry parameter) and
**3** (three `uint8_t` members) were measured.
`VUID-VkPushConstantRange-size-00297` and `VUID-vkCmdPushConstants-size-00369`
both require a multiple of 4.

### E30. Specialization-sized arrays and the copy check

Hand-written modules, one `OpCopyLogical` between two array types. The check is
unchanged by this revision (D17):

| Length operands | `spirv-val` | Check |
|---|---|---|
| one spec-constant id in both | **valid** | reported (a valid module is refused) |
| one constant id in both | valid | not reported |
| two spec-constant ids | invalid | reported |
| a spec constant and a constant | invalid | reported |
| two constant ids of equal value | invalid | not reported (more lenient than `spirv-val`) |
| two different values | invalid | reported |

Shaders compiled by `v2026.22`. It omits `ArrayStride` on a specialization-sized
array in a buffer, so these modules are invalid whether or not the copy is:

| Shape | Result | `spirv-val` of the module |
|---|---|---|
| `RWStructuredBuffer<S>` struct copy | refused (copy) | invalid: no `ArrayStride` |
| the same through a nested struct field | refused (copy) | invalid: no `ArrayStride` |
| `ConstantBuffer<S>` copied to a buffer | refused (copy) | invalid: missing `DescriptorSet` |
| read and write through a pointer | refused (copy) | invalid: access alignment |
| element read, whole-struct load | handed out | invalid: no `ArrayStride` |
| the array in `groupshared` and locals only | handed out | valid |

The invalidity of the refused modules was read with the length-id acceptance in
place, which let them out (a prototype of the first form of D17). That form was
dropped at sign-off: it released those four modules and no module Slang generated
that is valid. The hand-written one-id module is valid and **stays refused**.

Reflection: for a specialization-sized array in a structured buffer,
`spReflectionType_GetElementCount` throws. win-x64 surfaces an `SEHException`
(also measured on `main`); **linux-x64 aborts the process** (measured on the
prototype). An array of such a struct, or arrays sized by two constants, fail the
same two ways inside `Link`.

### E31. An array of an interface in a buffer

`[anyValueSize(16)] interface IFoo`, `struct Item { IFoo two[2]; };`. Both
platforms, `None` and `Default`; the first row also on `main` (win-x64).

| Access | Result |
|---|---|
| `StructuredBuffer<Item>`, read an element of `two`: dynamic buffer element index (`items[id.x].two[1]`), with or without `[anyValueSize]`; constant one (`items[0].two[0]`), with it (win-x64 only) | **crash in `getEntryPointCode`** |
| the same through `RWStructuredBuffer`, `ConstantBuffer` or `ParameterBlock` | valid |
| `StructuredBuffer<Item>` with another member read and `two` untouched | valid |

### E32. The downstream consumer (read-only, aggregates only)

All 235 `.slang` files of the Ahjo engine, each as its own program: 233 link and
reflect under the language standard it is written for; the other two do not
compile. 633 bindings. **No `(set, binding)` is shared in any program.**
Reflection output (names, types, counts, stages, formats, layouts, push
ranges) is identical between the PR head and the prototype. All 185 push ranges
are multiples of 4. Its C# calls neither batch mapper and reads reflection only
in tests. Shaders it generates at run time are not in this corpus.

### E33. The revision, prototyped in a scratch copy

D12 to D18's code and tests (not the documentation text), on a copy of the PR
head, in the approved form.

| Check | Result |
|---|---|
| `Ahjo.Vulkan.Slang.Tests`, PR head | 371 / 371 |
| with the revision | 390 / 390; build without warnings |
| `Ahjo.Vulkan.Slang.Native.Tests`, drift list changed | 6 / 6 |
| mutations of the library: no reflection merge; element type ignored; rule 9 first range only; no nested naming; no empty-range guard; no rounding; copy check accepting one length id; shared binding taking the first count, the first stages, or only the capacity; no type check | each fails at least one test |
| probe programs of E25 to E27, linux-x64 with the pinned library | reflection and all 204 module hashes identical to win-x64 |
| consumer corpus (E32) | identical |

The mutations of the reflection walk, the empty-range guard and the rounding, the
linux-x64 probes and the consumer corpus ran on the prototype before the mapper
merge and the copy-message change; neither touches the reflection walk.

Not prototyped or not run: all documentation and XML-doc text (the exception
messages are prototyped); the upstream note and its second `.slang` file inside
the repo (the source itself was run, both platforms); the blob release on a
failing call (written, but no fixture reaches it); the test suites and the mapper
on linux-x64; the rest of the solution, benchmarks, AOT publish.

### E34. The merged layouts under the validation layer

A scratch test, not part of the plan: reflect, `MapBindings`, create the set and
pipeline layouts and the pipelines on one NVIDIA device with the installed
Khronos validation layer.

| Programs | Validation errors |
|---|---|
| compute: structured buffers of two element types, fixed and unbounded; byte-address with structured; read-only with read/write; two constant-buffer types; two data layouts; two array counts; two texture counts and sample types; a fixed texture array with an unbounded one, capacity below the fixed length; two kernels sharing a layout | none |
| graphics: a vertex and a fragment structured buffer of different types, one binding | none |
| controls: the merged binding edited to a smaller count (4 programs), another type, or one stage only | `07991`, `07990`, `07988` as expected |

Pipeline creation only: nothing was written into a descriptor set or dispatched.

### D12. Declarations that share a binding

**Reflection merges identical declarations.** A declaration is merged into an
earlier one at the same corrected `(set, binding)` when both have the same
`SlangBindingType`, the same `SlangDescriptorCount` (never `Unknown`), and the
same buffer: neither has a buffer layout, or both have the same element type
pointer, size, members and refusal state. Stages are OR'd after attribution, in
both modes. `IsSpecializable` is OR'd. `ImageFormat` is kept only when equal,
else unknown. Everything else stays as separate entries, each with its own name.
Zero-count declarations are not descriptors: they neither merge nor share
(rule 11). Reflection compares Slang facts only; nothing in it computes a
`VkDescriptorType`.

- **The name** of a merged entry, and of its layout, is the first declaration's
  in walk order: the global scope (its implicit buffer, its descriptors in
  Slang's range order, which was declaration order for ordinary globals, then its
  blocks), then the entry points in composition order. Other names are not
  reported. Two entry-point declarations with different names therefore merge
  under whichever entry point was composed first.
- **`TryGetBufferLayout` throws `NotSupportedException`** at a slot whose
  declarations do not all have the same buffer, naming two of them, **also where
  the mapper maps the binding**; it answers when they differ only in count, and
  returns `false` when none has a buffer.

**The mapper merges equal descriptor types** (OPEN-13, option (c)). Both
`MapBindings` overloads emit one `DescriptorBinding` per binding number, in order
of first appearance in the span, which need not be sorted:

| Question | Answer |
|---|---|
| which entries share | all with one `Slot` and a non-zero count; zero-count entries add no type, count or stage |
| type | their common `MapBindingType` result. Two results refuse the set with `NotSupportedException`: sampled with storage image, texture with sampler (no combined type is substituted), uniform buffer with texture, and so on. No mutable type |
| all counts fixed | the largest |
| any count `Unbounded` or `Unknown`, no capacity overload | refused as a single such entry is today, naming the first |
| any such count, capacity overload | `capacity` is asked **once**, with the first such entry unmodified; the count is the larger of the answer and the largest fixed count. A zero answer throws `ArgumentOutOfRangeException`, as today |
| order of checks | every type conflict, in every slot, before `capacity` is asked anything |
| stages | OR'd |
| `BindingFlags` | none, as today |

The returned `Count` can exceed what `capacity` answered, so a pool is sized from
it. A caller that adds `VariableDescriptorCount` must not allocate fewer than a
fixed array sharing that binding declares. `capacity` sees one of the unsized
declarations, so a resolver keyed on `Name` answers for the first in span order
only; Vulkan sets no minimum for an unsized array, so the layout stays valid.

`MapBinding` on single entries and layouts built by hand are not checked.

**What neither layer can tell apart:** `StructuredBuffer<P>` and
`StructuredBuffer<P, ScalarDataLayout>` report one layout, because reflection
ignores structured data layouts (#282). Two `ParameterBlock`s on one set merge
although Slang emits invalid code for them (E20.10).

**Why the mapper.** Vulkan's rule is about the descriptor type, which only the
mapper computes, and a refusal in reflection would make a whole program, or a
whole set, unreadable because of one slot (rule 11, #176).

**This reverses the #180 decision** not to check slot uniqueness
(`docs/design/specs/2026-08-03-issue-180-constantbuffer-space-design.md` D2;
`src/Ahjo.Vulkan.Slang/CLAUDE.md`, "A third refusal"). Its two reasons no longer
apply: the check is not in the constructor, and fixtures exist. Its premise, that
no measured module produces a duplicate, was wrong (E25, E26).

Why not:

- **Refuse every difference** (the first form of this decision): refuses valid
  aliasing programs, bindless buffer arrays among them (E25).
- **Merge in reflection on type and count, ignoring the element:** still refuses
  read-only with read/write and differing counts, and hides which buffers share
  the slot.
- **Throw from the constructor, `Bindings` or `TryGetSet`:** loses correct
  bindings (#176) and the by-hand route.
- **Substitute a combined image sampler** for a texture and a sampler: a type no
  declaration has, with its own descriptor-write rules.
- **Ask `capacity` for every unsized entry** and take the largest: order
  independent, but not the approved form, and the contract is one question per
  binding.
- **Merge on name as well:** the reviewer's case with two names is valid.
- **Join all names:** consumers match `Name` against resource names.
- **Compare element type names:** generics and twins collide (E25).
- **Compare layouts only:** merges `Wrap<float4>` with `Wrap<uint4>`.
- **Compare `VkDescriptorType` in reflection:** puts the Vulkan interpretation
  back in the walk.

### D13. Resources inside a `ConstantBuffer<T>`

Facts travel with each declaration instead of through a `(set, slot)` dictionary.
A `ConstantBuffer`'s element binding ranges supply the facts of the descriptors
inside it, at `buffer slot + element offset`, recursively, so they get their leaf
field names, image formats and, for nested buffers, layouts. A binding range that
owns no descriptor range is ignored. The rule-9 correction applies to every
descriptor range the declaration owns (E26), which needs one new native call.

The nested set fix and the global names go beyond the finding. The first is a
precondition of D12 (E26); both are the same defect class (included, OPEN-14).

Why not: **reuse the buffer's name** for its contents (two descriptors, one
name, and not what SPIR-V or a block member is called); **dotted paths**
(members of blocks and structs are reported by leaf name); **name only the
entry-point case** (the global one is the same code).

### D14. Remove the stage comparison and the forced generation (#286)

`Spirv(i)` generates entry point `i` only, caches a success, and keeps nothing on
failure, as on `main`, with the cast and copy checks applied before caching.
`GenerateAll`, `TryGetModule`, the failure cache, `FindLayoutConflicts`,
`SlangBlockLayout`, `ReadInterfaceSlots` and `HoldsInterface` go. `WalkScopes`
stays with one caller. A crash or hang in code generation is again reached only
by asking for that entry point (`PerEntryPointUsage` reflection still generates
all of them).

The gap is documented, and pinned by a test: entry points of one program can lay
one unsized interface block out differently, and both are handed out. D5 still
refuses to size such a block.

Why not **keep the failure cache**: it served the shared pass, and repeating the
call gives the same exception (E28).

### D15. Remove the heap API (#287)

`TryGetBindlessHeap`, `SlangBindlessHeap`, `SlangBindlessBinding`, the heap
mapper, `SlangDescriptorHeap`, their tests and the one drift entry that loses its
caller go. The entry-scope tests' descriptor-type oracle moves into the test
project. The package documentation says that a program using `DescriptorHandle`
binds a set reflection does not report, names #287, and recommends handles
nowhere (this withdraws the handle alternative of D2 and D6).

### D16. Push-constant sizes

`MapPushConstantRange` rounds `Size` up to a multiple of 4, for global and entry
blocks. `SlangPushConstantRange.Size` and `SlangBufferLayout.Size` stay as
reflected. The documentation says to push the mapped range's size, zero-padding
the tail, wherever it called the reflected sizes the bytes to push.

Why not **round in reflection**: it would misdescribe the declared block.

### D17. Copy check: the message only

The predicate is unchanged. The message named interface values only, which is
false for an array sized by a specialization constant: it now names both measured
causes and what to do about each. The hand-written module that copies between two
arrays of one specialization-constant id is valid and **stays refused** (E30);
unit cases pin that and the neighbouring array shapes.

Why not **accept one length id** (the first form of this decision): it released
four invalid generated modules, and no valid generated module is known to be
refused.

### D18. Smaller corrections

Release the code blob when `getEntryPointCode` fails but returns one. Document
the new crash and invalid-output shapes (E30, E31). The upstream note's removal
condition covers both copy families, with a second repro source, and lists every
test to delete.

### Decided at sign-off, 2026-11-29

| Item | Subject | Decision |
|---|---|---|
| OPEN-13 | a rule that refuses every difference refuses valid aliasing programs (E25) | the mapper merges entries of one `VkDescriptorType`, with the largest count: D12 |
| OPEN-14 | D13 fixes more than reported | include both the nested set fix and the global names |
| item 4(b) of the review | accept two arrays with one length id | changed to the message only: D17 |
| OPEN-15 | specialization-sized arrays in buffers abort reflection or `Link` (E30), also on `main` | documented here, no code; the coordinating session files the follow-up issue |

Nothing is left open.

## Related

- #282 stays out of scope and follows this issue. E11's control shows the
  interface mismatch is separate from it.
- shader-slang/slang#12092, #14181 (interface layout), #10439, #11436, #9870,
  #8937, #6952 (descriptor heap).
- #255 (this), #170 (the `specialize()` crash; re-probe trigger is separate and
  unchanged), #166 spec E14 / D9 (its "route that works" statement holds for
  plain-data implementations only), #177 (`TypeConformances` on the request).
- `2026-11-28-issue-280-slang-session-defaults-design.md`: E5 answers its `dyn`
  note for this shape.
- #282 (reflection ignores `StructuredBuffer` data layouts): out of scope, to be
  done after this issue. E7.1 is the same kind of defect (reflected size differs
  from emitted) on a different path.
- #181: precedent for a narrow guard with a `docs/upstream/` repro and a stated
  retirement condition.
- *2026-11-29:* #286 (stage comparison) and #287 (bindless heap) take the work
  withdrawn by D14 and D15. D12 reverses the #180 spec's D2. #282 (structured
  data layouts) bounds what D12 can tell apart. #284 holds SPIR-V validation.

## Decided items

*Superseded in part, 2026-11-29:* OPEN-2, OPEN-7/9 (D15, #287), OPEN-8 (D14,
#286) and the handle alternative. Decided by the human on 2026-11-29: duplicate
bindings are merged or refused; the stage comparison and the heap API leave the
PR; the fixes of D16 to D18; then the answers under "Revision 2", "Decided at
sign-off". Nothing is open.

Every item the earlier rounds left open, as decided by the human on 2026-11-28.

| Item | Subject | Decision |
|---|---|---|
| OPEN-1 | interface layouts reported wrongly (E7.1, E11) | refuse them: D5 |
| OPEN-2 | descriptor heap unreported (E7.2, E13) | report it on request: D6 |
| OPEN-3 | filing the repro upstream | unchanged: nothing is filed; the user's call |
| OPEN-4 | other Slang versions | unchanged: unmeasured, not part of this work |
| OPEN-5 | invalid copy from read/write memory (E16) | refuse it: D11 |
| OPEN-6, OPEN-10 | entry-point uniforms (E18) | support them: D9 |
| OPEN-7, OPEN-9 | heap in default reflection (E17) | no: D8 is not shipped, D6 stands |
| OPEN-8 | stages with different layouts (E19) | refuse them, comparing all entry points: D10, redesigned after E23; covers interface-holding declarations only |
| OPEN-11 | further invalid output (E20) | no further checks here. One follow-up issue revisits full SPIR-V validation, starting with E20.1; the coordinating session files it |
| OPEN-12 | separately linked programs can disagree | documented (plan step 19), not detected |

Found while prototyping the combination, listed and not designed: three native
calls the package already makes are missing from the export drift list
(`spReflectionTypeLayout_getFieldBindingRangeOffset`,
`spReflectionVariableLayout_GetSpace`, `spReflection_getGlobalParamsVarLayout`).
