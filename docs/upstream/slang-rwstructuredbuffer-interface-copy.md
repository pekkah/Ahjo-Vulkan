# DRAFT — upstream report for shader-slang/slang

> **Not filed.** Tracked in this repo as
> [#255](https://github.com/pekkah/Ahjo-Vulkan/issues/255). The repro source is
> `slang-rwstructuredbuffer-interface-copy.slang` beside this file, kept
> separately so it can be re-run against a newer Slang without copy-pasting out
> of Markdown.
>
> Paste the sections from "Summary" up to, but not including, "When to remove
> the check" into a new issue at
> https://github.com/shader-slang/slang/issues/new. Suggested title:
>
> **SPIR-V: reading an interface-typed field from an `RWStructuredBuffer` element emits invalid `OpCopyLogical` with no diagnostic**
>
> Duplicate check (2026-11-28): searched the shader-slang/slang tracker. No
> matching issue found.

---

## Summary

Reading an interface-typed field from an element of an `RWStructuredBuffer` and
calling a method on it makes `slangc` exit 0 with no diagnostic and write a
SPIR-V module that is invalid: the stored existential value is copied with
`OpCopyLogical` as if it were the concrete type.

```
error: line 93: Result Type does not logically match the Operand type
  %39 = OpCopyLogical %Plain_std430_logical %38
```

That is the unoptimized (`-O0`) output. At the default level the result type is
the concrete type's one member:

```
error: line 87: Result Type does not logically match the Operand type
  %60 = OpCopyLogical %float %65
```

The same read from a `StructuredBuffer` of the same element is valid.

## Reproducer

`slang-rwstructuredbuffer-interface-copy.slang`:

```slang
[anyValueSize(16)] interface IShade { float4 shade(); }
struct Plain : IShade { float value; float4 shade() { return float4(value); } }
struct Item { IShade shading; float4 tint; }
RWStructuredBuffer<Item> gItems;
RWStructuredBuffer<float4> gOutput;
[shader("compute")] [numthreads(1, 1, 1)]
void computeMain(uint3 id : SV_DispatchThreadID) { gOutput[id.x] = gItems[id.x].shading.shade(); }
```

### Run

With the official release binaries (in this repository, the staged compiler
`native/slang/tool/<rid>/slangc`), and any `spirv-val`:

```sh
slangc slang-rwstructuredbuffer-interface-copy.slang -target spirv -profile spirv_1_5 -entry computeMain -stage compute -conformance "Plain:IShade=0" -o out.spv
spirv-val --target-env vulkan1.2 out.spv
```

As the control, change `RWStructuredBuffer<Item> gItems` to
`StructuredBuffer<Item> gItems`.

## Expected behaviour

A valid module, as for the `StructuredBuffer` control.

## Actual behaviour

| `gItems` | `slangc` | `spirv-val` |
|---|---|---|
| `RWStructuredBuffer<Item>` | exit 0, no diagnostic | **fails**: `Result Type does not logically match the Operand type` |
| `StructuredBuffer<Item>` | exit 0 | passes |

The same at `-O0` and `-O1`.

A `RasterizerOrderedStructuredBuffer<Item>` in a fragment shader and a read of
the field through a nested struct fail the same way. Reading another member of
the element, loading the whole element, and an `RWStructuredBuffer<IShade>` are
valid.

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
at `-O0` and `-O1`, with identical output hashes across the two platforms.

## Impact / workaround

Every call reports success, so a host has nothing to query that says the module
cannot be loaded. The ways around it are to use a `StructuredBuffer` when the
shader only reads, or a read/write buffer of the interface type itself. A host
can detect the invalid module by looking for an `OpCopyLogical` whose result
type is not a struct or array, or whose operand type is identical to or does not
logically match the result type.

## When to remove the check

The check is the refusal behind `SlangProgram.Spirv`, backed by
`src/Ahjo.Vulkan.Slang/Internal/SlangMismatchedCopy.cs`. It comes out when a
Slang release **pinned** in `Directory.Build.props` emits a valid module for the
command above. In that change:

- delete `Internal/SlangMismatchedCopy.cs` and its call in
  `SlangProgram.Generate`;
- delete its tests in
  `tests/Ahjo.Vulkan.Slang.Tests/SlangGenerationTests.cs`:
  `MismatchedCopy_UnitCases` (with the `Module` helper) and
  `Spirv_ReadOfAnInterfaceFieldFromReadWriteMemory_IsRefused`;
- keep the fixtures, and
  `Spirv_ReadOnlyOrUntouchedInterfaceMemory_Emits`.
