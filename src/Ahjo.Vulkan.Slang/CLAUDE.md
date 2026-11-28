# Ahjo.Vulkan.Slang — the compiler wrapper

The idiomatic layer over `Ahjo.Vulkan.Slang.Native`: `SlangCompiler` →
`SlangSession` → `SlangModule` / `SlangEntryPoint` → `SlangProgram` →
`SlangReflection`. Reflection produces `Slang*` description types that describe
what the *shader* declared; `SlangVulkanMapping` is the one place that converts
them into `Ahjo.Vulkan`'s `Pipelines/` types. It references `Ahjo.Vulkan` for
its vocabulary — `ShaderStages`, and those `Pipelines/` types — and nothing in
`src/Ahjo.Vulkan/` references it back.

Design record: `docs/design/specs/2026-08-01-issue-166-slang-support-design.md`
and its paired plan.

## Allocation posture — invariant #3 does not apply here

Compilation is **setup-time**. Nothing in this project is reachable from a frame
loop, and the zero-per-frame-allocation invariant covers `Recording/`, `Sync/`,
`Pools/` and `Memory/` in the wrapper. Allocating a `string[]`, a
`StringBuilder` or a pooled buffer while compiling a shader is correct here.

**Do not add a benchmark for this project**, and do not add a row to
`docs/benchmarks.md`. A benchmark whose subject is not on a hot path teaches a
future reader that it is one.

## The three rules that are easy to get wrong

**1. Diagnostics are read before anything else, on every call that offers
them.** `SlangUtf8.TakeDiagnostics` is the only way a blob is consumed: it reads
and releases in one step and clears the caller's pointer. A failure throws
`SlangCompilationException` carrying the text; a non-empty blob on a
*successful* call is a warning set and reaches `Warnings`. There must be no path
that returns an empty SPIR-V span instead of throwing — that is the acceptance
criterion issue #166 exists for, and `Compile_SyntaxError_ThrowsWithCompilerText`
is the guard.

Two Slang behaviours make this less obvious than it sounds, both measured on
`v2026.14.1`:

- `loadModule*` signals failure by returning `nullptr`, with no result code on
  the call at all. Check the pointer, not just an `rc`.
- `getEntryPointCode` can return `SLANG_OK` *and* an `error[…]` line in the
  diagnostics blob. That is not hypothetical: with `slang-glslang` absent it did
  exactly that for every optimization level above `None`
  (`failed to load downstream compiler 'spirv-opt'`) while handing back valid,
  completely unoptimized SPIR-V. `Ahjo.Vulkan.Slang.Native` ships that library
  now (issue #166, OPEN-1, resolved), so the diagnostic should no longer appear
  — `OptimizationLevels_ReachTheDownstreamCompiler` asserts it does not. Keep
  reading the blob regardless: a result code is not the whole answer here.

**2. `IModule*` is borrowed, `IEntryPoint*` is owned.** `ISession::loadModule*`
hands back a pointer the *session* owns — releasing it without an `addRef` first
corrupts the allocator's heap when the session is torn down (reproduced: `free():
corrupted unsorted chunks`). `SlangModule` therefore `addRef`s on construction
and releases exactly that reference on `Dispose`. `findAndCheckEntryPoint` and
`getDefinedEntryPoint` *do* add a reference per call, so `SlangEntryPoint` owns
its pointer outright. Do not "simplify" these into the same shape.

**3. UTF-8 in two categories, one rule each (invariant #1).** Compile-time
constants — the SPIR-V profile name, the default module name — are
`"…"u8` literals wrapped in `Utf8Name`, which is why
`SlangSessionDescription.SpirvProfile` is a `Utf8Name` and not a `string`.
Runtime-variable strings — paths, module names, entry-point names — go through
`SlangUtf8.ScopedUtf8`, which copies into a `stackalloc` scratch (or a pooled
rental when it does not fit), appends an explicit `0`, and exposes only a
`ReadOnlySpan<byte>` so the pointer can only be produced inside a `fixed` block
that covers the native call. `NativeUtf8Array` exists for the one case that
cannot be expressed with nested `fixed` statements: the session's search-path
array.

Never hand Slang a pointer into a `byte[]` that is neither pinned nor
null-terminated.

## Session defaults

- **Every `SlangSessionDescription` member's zero value is its default**, so
  `default`, `new()` and an explicit default compare equal, and the setters
  refuse undeclared values (`Optimization`, `LanguageVersion`, `MatrixLayout`:
  Slang substitutes silently for some of them). Store a new member the same way
  (issues #119, #280).
- **The language version is a `SessionDesc` compiler option.** The same entry on
  `TargetDesc` is silently ignored (measured, `v2026.22`).
- **Unset `MatrixLayout` is Slang row-major** (SPIR-V `ColMajor`) — the opposite
  of `slangc`'s default and of the build step's `.slang` items.

## Boundaries

- **Nothing here edits `src/Ahjo.Vulkan/`.** `SlangVulkanMapping` maps *onto* the
  existing `Pipelines/` description types; if a step seems to need a new one,
  that is a design question, not an edit. Keep the mapping confined to that one
  file — reflection returning `Slang*` types is what makes the Vulkan
  interpretation replaceable, and scattering `VkDescriptorType` decisions back
  into the reflection walk undoes it.
- **There is one composition path, and it is `SlangProgramBuilder`.** The
  session's convenience `Compile` composes `[module, ep₀, ep₁, …]` through the
  builder (plus any `SlangCompileRequest.TypeConformances`) and carries the
  module's warnings in through the internal `Link(string?)` overload. It used to
  own a second, identical composition; a second implementation of "the component
  order is the layout" can only drift from the first. Keep it that way.
- The integration point with the wrapper is
  `Device.CreateShaderModule(ReadOnlySpan<uint>)` and nothing else. No new
  `Device` overload was added and none should be.
- **`SlangAbortMessage` is the package's one never-throw API.** It decodes GPU
  crash data (`DeviceFaultReport.ShaderAbortMessages`, #245) and never calls
  Slang, so it follows the #242 crash-path posture — `TryDecode` returns
  `false`, `Describe` always returns text — rather than the
  diagnostics-as-exceptions rule above, which covers compiler diagnostics only.
  `SlangAbortLayoutTests` pins its layout to the pinned compiler; on a Slang
  bump, a failure there means re-probing spec Part C
  (`docs/design/specs/2026-10-05-issue-244-245-device-fault-khr-design.md`), not
  editing the expected offsets.
- **A zero-argument `abort()` kills the process.** It compiles cleanly and then
  code generation crashes inside `getEntryPointCode` (0xC0000005; upstream
  shader-slang/slang#13166). The first `Spirv` call for **any** entry point of
  the program reaches it, and so does `TryGetBindlessHeap`. Always call `abort`
  with a format string. There is no test for it, because the test would take the
  host down.
- `SlangProgram` can only be constructed from a successful
  `IComponentType::link`. Composition changes the layout — the same module
  reflected alone and inside a composite reports different sets and bindings —
  so the SPIR-V a caller fetches and the layout a caller reads must come from
  the same linked object. The type system is the cheapest place to enforce that;
  do not add a constructor that takes anything else.
- **Do not add a `Specialize` method.** `IComponentType::specialize` on a
  component whose global scope holds an interface-typed `ParameterBlock`
  segfaults inside Slang's type-legalization pass (reproduced 3/3, spec E14 has
  the stack trace). Interface conformance goes through
  `createTypeConformanceComponentType` instead. An API whose failure mode is
  SIGSEGV cannot ship behind a `try`.

  **This is a decision, not a deferral.** `SlangProgramBuilder` ships
  `AddTypeConformance` and no `Specialize`, and the omission is load-bearing
  rather than an oversight — the reasoning, in full:

  1. `specialize()` and the following `link()` both return **success** on the
     crashing shape. The process dies later, in `getTargetCode` /
     `getEntryPointCode` for the entry point that consumes the block, inside
     `Slang::legalizeTypes`. There is no result code to check and no exception
     to catch, so no amount of wrapper discipline turns it into a diagnostic.
  2. `createTypeConformanceComponentType` was verified on the same shape, with
     implementations that hold only a `float4`, to compose, link and emit valid
     SPIR-V — `Compose_TypeConformance_Links` is that test. So for plain data
     the capability is not missing; only the crashing route to it is. With
     resource-carrying implementations this route does not work either on
     `v2026.22`: see "Resource-carrying implementations (#255)" below.
  3. The interface-typed `ParameterBlock` case is
     specialization-**invariant** by design (spec E14): its reflected layout is
     byte-identical before and after, because what the block binds is one
     existential value buffer. `specialize()` would buy nothing here even if it
     worked. That is a statement about the *reflected* layout, whose size is not
     the emitted size (see "Resource-carrying implementations (#255)" below).
  4. `specialize()` *does* work for the `type_param` form, which is a different
     Slang mechanism and genuinely does change the layout. If a later phase
     wants it, it needs spec D9 rule 3's pre-flight guard — walk the
     unspecialized composite's layout and throw `NotSupportedException` when
     any global parameter's type-layout tree contains a
     `SLANG_TYPE_KIND_INTERFACE` node — and not the bare call.

  **The crash is `linux-x64` only.** Probed 3/3 on `v2026.14.1` / win-x64 with
  the identical sequence: `specialize`, `link`, `getEntryPointCode` and
  `getTargetCode` all return `SLANG_OK` with empty diagnostics and the entry
  point emits 1 460 bytes of SPIR-V. That does **not** make `Specialize`
  shippable — this package ships both RIDs, and an API that SIGSEGVs on one of
  them cannot have a per-platform contract — but it is what the upstream bug
  report should say, and it means point 4's guard is required rather than
  conditional. Spec OPEN-4(b).

  **Re-probed 2026-11-06 on `v2026.21`: still crashes. The sequence in the
  #170 issue body is not the crashing shape on its own.** A standalone C++
  repro, built against the official release archives, ran against
  `v2026.14.1` first as the control and then against `v2026.19` and
  `v2026.21`:

  - The issue's sequence run on `ShaderFixtures.InterfaceSurfaceModule`, whose
    `Glossy`/`Matte` hold only `float4` fields, does **not** crash on
    linux-x64 on any of the three versions. It ran 3/3 each through both
    `getEntryPointCode` and `getTargetCode`, emitted 1 460 bytes, and passed
    `spirv-val`. The win-x64 probe above measured this same shape, so its
    1 460 bytes were never a like-for-like comparison with the Linux crash.
  - The crash needs the concrete type to carry **resources**, which is E14's
    shape: `Glossy { float4 tint; Texture2D albedo; SamplerState samp; }`.
    With that, linux-x64 gets SIGSEGV (exit 139) in the fragment entry point's
    `getEntryPointCode` on `v2026.14.1`, `v2026.19` and `v2026.21` alike. That
    is 6/6 runs per version, across composites `[module, fs]` and
    `[module, vs, fs]`. On `v2026.21` the trace is the same as E14's:
    - frame 0 is `Slang::IRVarLayout::getTypeLayout()`;
    - below it are `declareVars` ×4, `legalizeInst`,
      `IRTypeLegalizationPass::processModule`, `legalizeTypes`,
      `linkAndOptimizeIR`, `_emitEntryPoints`, `_createEntryPointResult` and
      `ComponentType::getEntryPointCode`.
  - **win-x64 does not crash on that shape, but what it emits is invalid.** On
    `v2026.14.1` and `v2026.21`, 3/3 each, every call returns `SLANG_OK` with
    empty diagnostics. The fragment's SPIR-V then fails
    `spirv-val --target-env vulkan1.2` with
    `VUID-StandaloneSpirv-UniformConstant-06677`: legalization splits the
    texture and sampler out of `Glossy` and emits them as `UniformConstant`
    variables with no name, no `DescriptorSet` and no `Binding`. That is the
    same missing var layout that Linux dereferences, handled differently.
    "linux-x64 only" therefore describes the crash, not the defect.
    `specialize()` on this shape is broken on both shipped RIDs, which makes
    the decision above stronger.

  **Re-probed 2026-11-13 on `v2026.22`: unchanged.** Same resource-carrying
  shape, with `v2026.21` as the control. Each version and RID ran 12 times:
  `getEntryPointCode` and `getTargetCode`, across `[module, fs]` and
  `[module, vs, fs]`, 3 runs each.
  - linux-x64 gets SIGSEGV (exit 139) 12/12 on both versions, with the same
    `IRVarLayout::getTypeLayout()` ← `legalizeTypes` trace.
  - win-x64 returns `SLANG_OK` 12/12, and every output fails `spirv-val` with
    `VUID-StandaloneSpirv-UniformConstant-06677`. The SPIR-V is byte-identical
    between the two versions.
  - "Legalize resource selections across independent bindings" (#14358),
    which is in `v2026.22`, does not touch this.

  `Specialize` stays out, and the next Slang bump re-probes it again (#170
  holds the sequence). That re-probe must use the resource-carrying shape, and
  it must keep a version that crashed (`v2026.22` will do) as the control.

  **No upstream fix exists to wait for — checked 2026-08-18 against
  `v2026.14.1`, which is still Slang's latest release.** #170 was re-scoped from
  "file it upstream" to "re-probe on the next Slang bump", because the upstream
  record says the decision above is the *supported* shape rather than a
  stopgap:

  - The nearest already-fixed upstream bug is in the pin and does not help.
    shader-slang/slang#10314 (`ConstantBuffer<IFoo>` / `ParameterBlock<IFoo>`
    global interface params segfault) was fixed by PR #10776, merged
    2026-05-07 — months before `v2026.14.1`. That fix is in
    `slang-ir-typeflow-specialize.cpp` and covers the `-conformance` path only;
    this crash is in the type legalizer on the `specialize()` path and survives
    it.
  - **`AddTypeConformance` is the covered path, not the fallback.** Upstream's
    `tests/language-feature/dynamic-dispatch/parameterblock-interface.slang` is
    enabled and passing, driven by `-conformance` — which is what
    `createTypeConformanceComponentType` is. There is no upstream test for
    `ParameterBlock<IFoo>` through `specialize()` at all. Point 2 understates
    it: the crashing route is also the untested one.
  - shader-slang/slang#10749 (`lookupExternDeclRefType` segfault) looks adjacent
    and is not this bug — it is link-time type specialization
    (`export struct X : Y = Z`) reaching `getTypeLayout` with a null
    `programLayout`, a different trigger and a different crash site. Its fix,
    PR #10769, has been open since 2026-04-10 and is still unmerged. Do not cite
    it as the pending fix for this.
  - No open upstream issue matches this repro. That is a fact about the tracker
    as of 2026-08-18, not an invitation to file one.

  If a later phase genuinely needs specialization over an interface-typed
  block, the shader-side shape to try first is the struct wrapper —
  `ParameterBlock<Params>` with an `ISurface` *field* rather than
  `ParameterBlock<ISurface>` — which upstream covers as passing in
  `parameterblock-struct-interface-field.slang`. Unverified here: it can only be
  probed on `linux-x64`, and win-x64 does not crash to begin with. The one
  merged change worth re-probing after the next release is PR #11667
  (2026-08-03, existential dynamic-dispatch specialization), though it too is in
  the typeflow pass rather than the legalizer, so expect no change. (Confirmed:
  `v2026.19` and `v2026.21` both contain it and both still crash, 2026-11-06.)

## Resource-carrying implementations (#255)

Design record:
`docs/design/specs/2026-11-28-issue-255-conformance-resources-design.md`.

- **The defect.** On `v2026.22`, when the only type conformance in a program
  names an implementation that holds a resource, Slang packs the resource into
  the existential value buffer as integers and `OpBitcast`s them to the opaque
  type (a `StructuredBuffer` field gives the logical-pointer variant). Every call
  returns success, with no diagnostic, and `spirv-val` rejects the module. Both
  shipped RIDs, byte-identical modules. With two or more conformances Slang
  reports `error[E41014]`; some field kinds are diagnosed even with one.
- **The guard.** `SlangProgram.Spirv` runs `Internal/SlangOpaqueBitcast` over the
  generated words before caching the blob, and throws
  `SlangCompilationException` on a match. It is **post-emit**, which is possible
  because this path crashed in none of the measured cells (unlike
  `specialize()`), and **unconditional**, because such a cast is invalid
  wherever it came from. It recognises this one defect and is not a SPIR-V
  validator.
- **One generation pass, three checks, in this order.** The first `Spirv` call
  generates every entry point (`GenerateAll`) and caches each module or failure.
  `Generate` applies the cast check above, then `Internal/SlangMismatchedCopy`
  (an `OpCopyLogical` between types that do not logically match, spec E16);
  after every module exists, `Spirv` applies the stage comparison below. The
  copy check refuses two families, and its repro in `docs/upstream/` covers only
  the first (an interface field read from a read/write buffer element): before
  retiring it, also run `Spirv_AnInterfaceInANestedStructOfABlock_IsRefused`,
  which covers an interface value in a struct nested inside a constant buffer or
  parameter block.
- **Do not widen the predicate, and do not replace it with a check on the
  conforming type's field kinds** (spec, "Why not the alternatives"). The set of
  result types is the one measured against `spirv-val`: it matched the 267
  invalid modules of 488 and none of the 221 valid ones, on each platform. A
  field-kind check in `Link` would refuse programs that emit valid SPIR-V (unused
  conformances, unread resources at `Default`) and would reimplement Slang's
  opaque-type classification over reflection.
- **Retirement.** The guard comes out when a pinned Slang reports `E41014`, or
  emits valid SPIR-V, for the repro in
  `docs/upstream/slang-singleton-conformance-opaque-bitcast.{md,slang}`. The
  report lists what to delete. `SlangResourceConformanceTests` failing after a
  pin bump is the prompt to re-run it. Not filed upstream.
- **Block size** of an interface-typed buffer is rule 12 below.
- **The descriptor heap**, which handles bind and which makes them an
  alternative for an implementation that needs resources, is rule 13 below.
- **The stage comparison** (spec E23, D10). Two modules are compared only at a
  `(set, binding)` where reflection's scope walk finds **exactly one
  declaration, and its buffer holds an interface value**
  (`SlangReflection.ReadInterfaceSlots`). Every member path both modules have
  there must have the same offset and array stride. A slot a module declares
  more than one buffer variable at is not read, and names are not part of the
  key. The walk runs without the push-constant and stage steps, so a program
  whose push blocks reflection refuses is still compared; nothing is walked
  unless two modules were generated. **Not compared:** blocks reached through a
  descriptor handle, slots two declarations share, buffers holding no interface
  value, programs the walk refuses (`NotSupportedException`), differences in
  extent only, push-constant blocks, memory behind a pointer, and separately
  linked programs. **Do not widen the key or match by name without
  re-measuring:** the descriptor heap and raw byte buffers legitimately differ
  per module, and an earlier `(set, binding, name)` key refused valid programs
  (spec E23). `SlangStageComparisonTests` holds both sides.
- **Invalid output no check catches** (spec E20), handed out or worse: a block
  with an interface field copied from a `ParameterBlock` into a local and
  modified; a `groupshared` struct with an interface field; a write of an
  interface field through a pointer (invalid on win-x64, never returns on
  linux-x64); a resource-carrying implementation read from an interface field of
  an `RWStructuredBuffer`; an entry-point `uniform` array of an interface
  (segfault); and, not about interfaces, a write through a pointer to a concrete
  struct. The checks are not SPIR-V validation and are not to be grown into it
  shape by shape: that question is
  [#284](https://github.com/pekkah/Ahjo-Vulkan/issues/284).

## Reflection — fourteen rules Slang does not hand you

Every one of these was measured against `OpDecorate DescriptorSet` / `Binding`
in the SPIR-V Slang emitted, not read off a header, and every one of them looks
like a simplification opportunity to someone who has only read the header. The
tests in `tests/Ahjo.Vulkan.Slang.Tests/SlangReflectionTests.cs` assert against
the emitted SPIR-V for exactly that reason — reflection agreeing with itself
proves nothing.

1. **The set index is an accumulated offset, not a lookup.**
   `setOf(block) = setOf(enclosing scope) + GetOffset(blockVarLayout, SUB_ELEMENT_REGISTER_SPACE)`,
   with `setOf(global scope) = 0`.
   `spReflectionTypeLayout_getSubObjectRangeSpaceOffset` is **the wrong
   function** — it returns `0` for every sub-object range, including blocks that
   demonstrably land in spaces 1 and 2. Do not "fix" the walk back onto it; the
   call site carries a comment saying so.
2. **The global scope does not necessarily own set 0.** A program whose global
   scope declares only `ParameterBlock`s — the natural shape once a material
   system has put everything in a block — puts its first block at set 0. A
   hardcoded "globals own 0, blocks start at 1" is off by one everywhere.
3. **A `ParameterBlock` whose element carries ordinary data silently owns
   binding 0.** Slang allocates an implicit uniform buffer there, shifts every
   listed range up by one, and reports no descriptor range for it. Derived from
   `GetSize(elementTypeLayout, UNIFORM) > 0`. **The global scope does not share
   this asymmetry** — its implicit constant buffer *is* listed, so applying the
   rule there double-counts binding 0. Getting this wrong shifts every binding
   in every material.
4. **Set indices can be sparse, and the loop index is not the set number.**
   `[[vk::binding(7, 2)]]` is reported at loop index 1 for set 2; the number is
   `getDescriptorSetSpaceOffset`.

5. **An unbounded array is reported, not refused.** `SLANG_UNBOUNDED_SIZE` (-1)
   and `SLANG_UNKNOWN_SIZE` (-2) become `SlangDescriptorCount`, which has no
   readable number unless the kind is `Fixed`; the capacity decision belongs to
   `SlangVulkanMapping.MapBinding(binding, descriptorCount)`. The index-offset
   and space-offset sentinels still throw from the walk, because those leave no
   binding number to report. `-1` is measured
   (`Reflection_UnboundedArray_ReportsBindingInsteadOfThrowing`); `-2` is mapped
   from the header and untested — the unspecialized `type_param` form, the
   obvious candidate, reports **zero** descriptor sets rather than a sentinel
   count, so there is no fixture for it.

6. **The binding-range pass is how a `(set, slot)` gets back to what declared
   it, and it is route 1 of a measured ladder.**
   `getBindingRangeDescriptorSetIndex` + `getBindingRangeFirstDescriptorRangeIndex`,
   then the *same* `getDescriptorSetSpaceOffset` /
   `getDescriptorSetDescriptorRangeIndexOffset` calls the walk uses, produce keys
   that match the SPIR-V-verified bindings exactly — including the sparse case,
   where `[[vk::binding(7, 2)]]` joins to set 2 rather than to its loop index.
   Unlike `getSubObjectRangeSpaceOffset` (rule 1) these are **not** the wrong
   functions; `Reflection_BindingNames_MatchTheSpirvVariableNames` is the oracle
   and compares each reported name against the module's `OpName` at that very
   `(set, binding)`. The pass is additive: it never modifies the descriptor walk,
   so a key it cannot produce costs a name rather than a binding. Five binding
   types are skipped and each skip is load-bearing — `PARAMETER_BLOCK` (the walk
   recurses into it), `PUSH_CONSTANT` (it joins to slot 0 of the enclosing set,
   which is somebody else's constant buffer), `EXISTENTIAL_VALUE` (it joins
   to the block's own synthesized binding and has a null leaf variable), and
   `VARYING_INPUT` / `VARYING_OUTPUT` (an entry point's varying parameters, which
   are not descriptors; rule 14).

7. **`spReflectionTypeLayout_getBindingRangeImageFormat` is not a total
   function.** Called on the `SLANG_BINDING_TYPE_EXISTENTIAL_VALUE` range that a
   `ParameterBlock<ISurface>`'s element scope reports, it takes the process down
   with `0xC0000005` — no result code, no exception, just a dead test host.
   Every *other* call on that same range returns normally, so nothing about the
   range looks dangerous until this one is made. Do not assume the rest of this
   call family is total either — the member walk checks
   `SLANG_TYPE_KIND_STRUCT` before `GetFieldCount` for the same reason.

   **`SlangReflection.ImageFormatOf` guards it in two layers, and only the
   second one is the crash guard.** The kind test (texture / typed buffer, the
   only declarations `[[vk::image_format]]` applies to) is *narrowing*; behind
   it, a null check on
   `spReflectionTypeLayout_getBindingRangeLeafVariable` refuses the call for
   exactly the condition upstream dereferences. That accessor reads the same
   field and is safe by construction — same prologue, then a plain `convert` —
   and is measured returning null on the crashing range. So widening the kind
   test is no longer fatal, which it was before;
   `ImageFormat_ExistentialRange_IsUnknownRatherThanFatal` pins that by passing
   `SLANG_BINDING_TYPE_TEXTURE` for the existential range on purpose, and
   removing the null check makes it crash the run rather than fail (verified).

   **Root cause, traced (#181).** `slang-reflection-api.cpp`'s
   `getBindingRangeImageFormat` null-checks the type layout and bounds-checks the
   index, then dereferences `BindingRangeInfo::leafVariable` — a raw
   `VarDeclBase*` — with no null check. That field is **null** for an
   `EXISTENTIAL_VALUE` range, which describes a synthesized value buffer rather
   than a declared variable. So **the hazard is a null leaf variable, not the
   binding-type kind as such**: that is the condition to reason about if this
   guard is ever revisited, and it is why a kind-based predicate must stay
   narrow rather than enumerate the kinds someone has happened to measure.
   **Reproduces on win-x64 (`0xC0000005`) *and* linux-x64 (`SIGSEGV`)** — unlike
   #170, this one is not platform-specific, which the unconditional dereference
   predicts. Standalone C repro and the drafted upstream report:
   `docs/upstream/slang-getbindingrangeimageformat-crash.md` and `.cpp`. Tracked
   as #181; the upstream number belongs here once filed.

   **The upstream fix has merged once and been reverted, so no release has
   it.** PR [#11344](https://github.com/shader-slang/slang/pull/11344) routed
   both format getters through a helper that null-checked the variable first,
   which is the same guard by the same reasoning. It was **closed unmerged on
   2026-10-09**. Its takeover,
   [#13537](https://github.com/shader-slang/slang/pull/13537), merged on
   2026-10-15 **with** that helper. It was **reverted on 2026-10-16** by
   [#13712](https://github.com/shader-slang/slang/pull/13712), so `v2026.21`
   and `v2026.22` ship the original unguarded accessor. The re-land,
   [#13987](https://github.com/shader-slang/slang/pull/13987), is open and
   null-safe, with no existential test. **Re-run on 2026-11-13 against
   `v2026.22`:**
   - win-x64 fails 3/3 with `0xC0000005`;
   - linux-x64 fails 3/3 with SIGSEGV (exit 139), and frame 0 is still the
     accessor itself.

   The 2026-11-06 run against `v2026.21` gave the same results.

   Both layers stay. They come out when a pinned Slang no longer crashes on the
   repro in `docs/upstream/`, and not when an upstream PR merges: one already
   merged and was backed out.

8. **Member offsets come from `SLANG_PARAMETER_CATEGORY_UNIFORM`, and the test
   asserts them against `OpMemberDecorate … Offset`.** A default or wrong
   category produces offsets that look plausible and are silently wrong — the
   failure issue #175 exists to prevent, and the one that survived a 97-test
   suite. `BufferLayout_MaterialBlock_OffsetsMatchTheEmittedSpirv` reads the
   emitted module's member decorations and compares; do not change the category
   without moving that assertion with it. `BufferLayout_WideningAMember_Changes…`
   is the other half: two fixtures differing only in `float2` → `float4`, whose
   layouts must differ. It cannot be made green by editing a constant, which is
   the whole point of keeping a near-duplicate shader in the fixture file.

9. **Slang's descriptor-set view loses the space of a global `ConstantBuffer<T>`
   that carries an explicit `[[vk::binding(n, space)]]`.** Measured on
   `v2026.14.1` / win-x64: the range is emitted into the record for space 0 with
   its binding index intact, so both the walk and the binding-range join key it
   to the wrong set — and, when something else already owns that key, silently
   rename it. `CollectSpaceCorrections` repairs the space from the declaring
   field's `spReflectionVariableLayout_GetSpace(field, DESCRIPTOR_TABLE_SLOT)`,
   which agreed with `OpDecorate DescriptorSet` in all 19 shapes probed and was
   a no-op in the 13 Slang already gets right. **The correction is deliberately
   inert whenever Slang agrees with itself**, so it retires when upstream fixes
   the view — do not "simplify" it into an unconditional override, and do not
   call `GetFieldCount` on a scope whose kind is not `SLANG_TYPE_KIND_STRUCT`
   (rule 7's family is not total; a conformance-linked
   `ParameterBlock<ISurface>`'s element scope is `SLANG_TYPE_KIND_INTERFACE`).
   Issue #180.

10. **The global scope is not always a struct.** Measured on `v2026.14.1` /
    win-x64: as soon as a module declares loose ordinary data at file scope
    (`float4 gTint;`), `spReflection_getGlobalParamsTypeLayout` returns a
    **`SLANG_TYPE_KIND_CONSTANT_BUFFER`** wrapper whose element is the real
    struct scope. **The wrapper's descriptor-set records are unusable** — they
    list the element's ranges *plus* the implicit buffer, with no constant offset
    between the two index spaces (`+1` for one record and `+0` for another in the
    same module), and they report the implicit buffer's index offset as `0` where
    SPIR-V decorates `1`. `UnwrapGlobalScope` therefore discards them, walks the
    element, and synthesizes the implicit buffer from
    `spReflection_getGlobalParamsVarLayout`'s `GetSpace`/`GetOffset` under
    `DESCRIPTOR_TABLE_SLOT`, which matched `OpDecorate` in every shape probed.
    `spReflection_getGlobalConstantBufferBinding` does **not** work — it returns
    `0` and is wrong wherever the implicit buffer is not at slot 0. **Test for
    `== CONSTANT_BUFFER`, never for `!= STRUCT`**: rule 7's call family is not
    total and issue #181 is still open, so an unmeasured kind must fall through
    to the ordinary path rather than into a `GetFieldCount`. Widening it to
    `!= STRUCT` leaves the suite green — the narrow test is the one that is
    *safe*, not the one that is *necessary*, and that is exactly why it must not
    be "simplified". Note also that the implicit buffer takes **slot 0 and pushes
    the resources up** unless something is explicitly bound there, which is why
    `ReflectionLooseGlobalsWithExplicitSpace` (where `[[vk::binding(0, 0)]]`
    claims slot 0) is the fixture that can tell a reported offset from a
    hard-coded one. Issue #180.

11. **A zero-length resource array is a real descriptor range with a count of
    literally zero, and the binding number is reserved.** Measured on
    `v2026.14.1` / win-x64: `Texture2D gTex[0];` compiles, and
    `getDescriptorSetDescriptorRangeCount` returns `0` — not a sentinel, so
    `Fixed(0)` is a legitimate report and reflection keeps making it. The slot is
    consumed exactly as a four-element array's would be (delete the declaration
    and every following resource moves down one), and the emitted SPIR-V
    decorates **no variable** at it; nothing can index it (`error[E30029]`
    statically, `error[E99997]` dynamically). It is reachable without anyone
    typing `[0]` — `gMaps[NUM_MAPS]` with `NUM_MAPS = 0` — and a
    struct-of-resources array yields one zero-count range **per member**.
    **So it is not a Vulkan descriptor binding, and `SlangVulkanMapping` says so
    at every entry point**: `MapBindings` omits it (the result is therefore not
    positionally aligned with `reflection.Bindings(i)` — key on `Slot`),
    `MapBinding` refuses it, and `MapBinding(binding, count)` refuses to size it.
    The three must keep agreeing: emitting `descriptorCount = 0` and omitting the
    binding are both legal Vulkan and are **not compatible with each other** — a
    set allocated from one layout fails
    `VUID-vkCmdBindDescriptorSets-pDescriptorSets-00358` against a pipeline
    layout built from the other (measured, NVIDIA + validation layer). Emitting
    `descriptorCount = 0` is *not* an option here anyway:
    `DescriptorBinding.Count == 0` is `Ahjo.Vulkan`'s sentinel for a zeroed span
    element and is rewritten to `1` (`src/Ahjo.Vulkan/Lifecycle/Device.cs`, issue
    #119) — **do not "fix" that guard**, and do not move this rule into
    `SlangReflection`: refusing a program there would make two perfectly usable
    bindings unreachable because of one nobody can reference, which is the
    failure #176 removed. Issue #183.
    A set whose *every* binding is zero-count therefore maps to an **empty**
    `DescriptorBinding[]`, which `Device.CreateDescriptorSetLayout` accepts as a
    layout with zero bindings (issue #191) — the three entry points still agree:
    `MapBindings` omits, `MapBinding` refuses, `MapBinding(binding, count)`
    refuses.

12. **An interface value's layout is reported only where it was measured to be
    right** (#255, design spec E11 / E12). Slang's reflection is front-end only:
    it gives an interface value `16 + N` bytes at an alignment of 1, with none of
    the std140 or std430 padding the backend applies, and without
    `[anyValueSize(N)]` the emitted size is inferred per code generation, so no
    single number exists (reflection says 32). `CheckInterfaces` records a
    refusal on the `SlangBufferLayout` unless all of these hold:
    - every interface on the path declares `[anyValueSize(N)]` itself (a base
      interface's attribute does not count), `N` at least 16 and a multiple of 16;
    - every field on the path starts at a multiple of 16 within its struct;
    - every nested struct holding one has a size that is a multiple of 16;
    - every array whose element holds one has a stride that is a multiple of 16;
    - the buffer element's size is a multiple of 8 (not applied to push-constant
      blocks: it is about structured stride).

    The refusal is thrown when the layout is read, never during construction, so
    the binding stays reportable (#176). **The conditions are a model of Slang's
    padding, exact on what was measured: do not relax one without re-measuring.**
    The attribute is found with `spReflectionType_FindUserAttributeByName`;
    `spReflectionType_GetUserAttributeCount` returns `0` for the same type.
    `SlangExistentialLayoutTests` asserts both directions against the SPIR-V
    through `TryGetBufferLayoutUnchecked`; a precondition failing there after a
    Slang bump means shader-slang/slang#12092 or #14181 moved.

13. **The bindless heap is read from the emitted module** (spec E13, D6).
    `TryGetBindlessHeap` generates every entry point and
    `SlangDescriptorHeap` classifies the variables whose `DescriptorSet` is
    `spReflection_getBindlessSpaceIndex`: samplers at binding 0, combined image
    samplers at 1, everything else at 2. None of the cheaper signals decides it:
    - the space index is reserved even when nothing uses a handle;
    - the `usesBindlessResourceHeap` metadata is true for acceleration-structure
      handles and under `spvDescriptorHeapEXT`, which bind no set;
    - `isParameterLocationUsed` on the heap set reports every binding from the
      first used one upward;
    - handle types in the layout miss a handle built from raw bits.

    Default reflection does not generate code for the heap (D8, rejected): every
    `Reflection` would then be exposed to the crashes and the hang of spec E17,
    to save one explicit call. So the heap is not in `Bindings`,
    `DescriptorSetCount` or `SetLayoutSlotCount`, and
    `SlangVulkanMapping.MapBindings(heap, capacity)` refuses a binding holding
    several descriptor types.

14. **Entry-point `uniform` parameters have their own scopes** (spec E18, D9),
    from `spReflectionEntryPoint_getVarLayout`:
    - a resource's binding is the scope's `DESCRIPTOR_TABLE_SLOT` offset plus the
      range's index offset, and a `ParameterBlock` parameter's set is the scope's
      `SUB_ELEMENT_REGISTER_SPACE` offset plus the sub-object offset. Both scope
      offsets can be sentinels and throw;
    - **Slang adds the scope's slot offset to every listed binding inside such a
      block, at every depth, but not to the block's implicit buffer at 0.** It
      looks like a bug and the driver sees it, so it is reproduced;
    - rule 9's space correction applies here too, and both binding-range passes
      skip `VARYING_INPUT` / `VARYING_OUTPUT`;
    - ordinary data makes the scope a `CONSTANT_BUFFER` wrapper (test `==`, rule
      10's reason) with the `PUSH_CONSTANT_BUFFER` category. A wrapper without it
      is refused: no probed graphics or compute shape produces one;
    - **every push-constant block starts at byte 0**, so only a program with
      exactly one reports it. The package rejects ray-tracing stages when
      linking, so this covers graphics and compute.

Four further constraints, all about refusing rather than guessing:

- Two or more global `[[vk::push_constant]]` blocks throw when **reflection** is
  built (it exposes a buffer *index*, not the byte offset
  `VkPushConstantRange.Offset` needs). A global block beside entry-point data, or
  data on two entry points, throws from `PushConstantRanges` and
  `TryGetPushConstantLayout` when they are read.
- An interface value's layout (rule 12) throws from `TryGetBufferLayout`, or from
  both push-constant members.
- An unmeasured entry-point scope shape (rule 14) throws when reflection is
  built.
- A matrix-typed vertex input throws from **`MapVertexAttribute`** (it returns
  one description and a matrix needs `SizeInLocations` of them; the per-location
  component count follows the matrix layout, measured in both). The split is
  deliberate: reflection can report a matrix perfectly well, and only the
  `VkFormat` mapping has to give up on it.

Do not replace any of these throws with a plausible value — each would produce a
pipeline that builds and then mis-binds.

One more refusal was considered for #180 and deliberately not added (that
issue's OPEN-1): `Group` does not check for two bindings sharing a `(set, slot)`,
so should one ever survive rule 9's correction it still reaches
`Device.CreateDescriptorSetLayout` — which validates only the
variable-descriptor-count ordering
(VUID-VkDescriptorSetLayoutBindingFlagsCreateInfo-pBindingFlags-03004) and
nothing about slot uniqueness — silently.

Stage attribution is opt-in (`SlangStageAttribution.PerEntryPointUsage`) because
it generates code, for every entry point. A global push-constant block has the
program union as its stages in **both** modes: `isParameterLocationUsed` reports
a push constant as unused even for a stage whose SPIR-V provably reads it. An
entry point's push-constant block, and its `uniform` resources, have that entry
point's stage in both modes (rule 14).
