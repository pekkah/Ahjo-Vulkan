# DRAFT — upstream report for shader-slang/slang

> **Not filed.** Tracked in this repo as
> [#255](https://github.com/pekkah/Ahjo-Vulkan/issues/255). The repro source is
> `slang-singleton-conformance-opaque-bitcast.slang` beside this file, kept
> separately so it can be re-run against a newer Slang without copy-pasting out
> of Markdown.
>
> Paste the sections from "Summary" up to, but not including, "When to remove
> the guard" into a new issue at
> https://github.com/shader-slang/slang/issues/new. Suggested title:
>
> **SPIR-V: a single type conformance to a resource-carrying implementation emits invalid `OpBitcast` with no diagnostic (`E41014` is skipped)**
>
> Duplicate check (2026-11-28): searched the shader-slang/slang tracker for the
> one-implementation case. No matching open issue. See "Prior art upstream".

---

## Summary

An interface implementation that holds a resource cannot be packed for dynamic
dispatch, and Slang says so with `error[E41014]` when two or more
implementations are conformed. When the resource-carrying implementation is the
**only** conformance, `slangc` exits 0 with no diagnostic and writes a SPIR-V
module that is invalid: the resource is read out of the existential value buffer
as integers and `OpBitcast` to the opaque type.

```
error: line 55: Expected Result Type to be a pointer or int or float vector or scalar type: Bitcast
  %47 = OpBitcast %46 %44
```

## Source reading

**Read from upstream source at tag `v2026.22`, not verified by building Slang.**

In `source/slang/slang-ir-lower-dynamic-dispatch-insts.cpp`:

- `canTypeBeStored` rejects opaque types on targets without bindless resource
  types (CPU, CUDA and Metal are the bindless ones), and `E41014` is emitted
  from `tryCalculateAnyValueSize`.
- `lowerUntaggedUnionType` returns early when `tryGetSinglePayloadType` finds
  one payload type, so a one-type set never reaches that size calculation.
- The any-value marshalling pass (`marshalResourceHandle`) then emits the casts.

This matches the one-versus-two split below. It does not explain why some field
kinds are still diagnosed with one conformance; that was not traced.

The early return arrived with
[shader-slang/slang#12459](https://github.com/shader-slang/slang/pull/12459)
(merged 2026-08-15). `v2026.23` (2026-11-26) differs from `v2026.22` in this
file and in the marshalling file only by include paths, so the same behaviour is
expected there, but it was not measured. No version other than `v2026.22` was
measured.

## Prior art upstream

Upstream's tests for this diagnostic each have at least two implementations in
play:

- `diagnose-opaque-types-in-impl.slang`
- `diagnose-opaque-buffer-types-in-impl.slang`
- `tests/diagnostics/resource-type-in-dynamic-dispatch.slang`

Searches of the tracker on 2026-11-28 found no open issue for the
one-implementation case. Nothing has been filed or commented.

## Reproducer

`slang-singleton-conformance-opaque-bitcast.slang`:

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

### Run

With the official release binaries (in this repository, the staged compiler
`native/slang/tool/<rid>/slangc`), and any `spirv-val`:

```sh
slangc slang-singleton-conformance-opaque-bitcast.slang -target spirv -profile spirv_1_5 -entry fragmentMain -stage fragment -conformance "Textured:IShade=0" -o out.spv
spirv-val --target-env vulkan1.2 out.spv
```

Then add `-conformance "Plain:IShade=1"` to the first command, and, as the
control, pass only `-conformance "Plain:IShade=1"`.

## Expected behaviour

`error[E41014]` for the single conformance to `Textured`, the same as when a
second implementation is conformed — or a valid module.

## Actual behaviour

| Conformances | `slangc` | `spirv-val` |
|---|---|---|
| `Textured` alone | exit 0, no diagnostic | **fails**: `Expected Result Type to be a pointer or int or float vector or scalar type: Bitcast` |
| `Textured` and `Plain` | `error[E41014]: type cannot be packed for dynamic dispatch` | no module |
| `Plain` alone | exit 0 | passes |

The same split at `-std 2018` and `-std 2026`, and at `-O0` and `-O1`.

### Second form: `createDynamicObject`

No interface-typed parameter is needed. Replace the `ParameterBlock` declaration
with

```slang
uniform uint gId;
StructuredBuffer<uint4> gData;
```

and the body of `fragmentMain` with

```slang
return createDynamicObject<IShade>(gId, gData[0]).shade();
```

The three results are the same.

## Environment

| | |
|---|---|
| Slang | `v2026.22`, official release binaries, not a local build |
| `spirv-val` | SPIRV-Tools `v2026.4`, `--target-env vulkan1.2` |
| Platforms | Windows 11 x64; Ubuntu x86_64 (WSL2), `slang-2026.22-linux-x86_64.tar.gz` |
| Target | `-target spirv -profile spirv_1_5` |
| Measured | 2026-11-28 |

## Platform specificity

**Not platform-specific.** win-x64 and linux-x64 gave the same results, 3 runs
per combination, with identical output hashes across the two platforms.

## Impact / workaround

Every call reports success, so a host has nothing to query that says the module
cannot be loaded. The ways around it are to keep resources out of the
implementation, to use the concrete type, or to select the type at link time
(`extern struct` / `export struct`). A host can detect the invalid module by
looking for an `OpBitcast` whose result type is an image, sampler, sampled
image or acceleration structure type, or a pointer outside
`PhysicalStorageBuffer`.

## When to remove the guard

The guard is `SlangProgram.Spirv`'s refusal, backed by
`src/Ahjo.Vulkan.Slang/Internal/SlangOpaqueBitcast.cs`. It comes out when a
Slang release **pinned** in `Directory.Build.props` reports `E41014` (or emits
valid SPIR-V) for the `Textured`-only command above. In that change:

- delete `Internal/SlangOpaqueBitcast.cs`, its call in `SlangProgram.Generate`
  and `tests/Ahjo.Vulkan.Slang.Tests/SlangOpaqueBitcastTests.cs`;
- update `Spirv_SingleResourceConformance_RefusesTheInvalidModule` and the
  whole `Spirv_UnreadResourceFields_AreRefusedOnlyWhenTheCastSurvives` test, in
  `SlangResourceConformanceTests.cs`, to the new behaviour. Both halves of the
  second depend on Slang's own check going by type, so a Slang that reports
  `E41014` is expected to report it at `Default` too (not measured);
- keep the fixtures.
