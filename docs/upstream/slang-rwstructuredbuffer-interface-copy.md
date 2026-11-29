# DRAFT — upstream report for shader-slang/slang

> **Not filed.** Tracked in this repo as
> [#255](https://github.com/pekkah/Ahjo-Vulkan/issues/255). The repro sources are
> `slang-rwstructuredbuffer-interface-copy.slang` and, for the second family,
> `slang-nested-struct-interface-copy.slang`, both beside this file, kept
> separately so they can be re-run against a newer Slang without copy-pasting out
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

## Second family: a nested struct in a block

An interface value in a struct nested inside a `ConstantBuffer` or
`ParameterBlock`, read into a local and reassigned, gives the same invalid
instruction. `slang-nested-struct-interface-copy.slang`:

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

```sh
slangc slang-nested-struct-interface-copy.slang -target spirv -profile spirv_1_5 -entry fragmentMain -stage fragment -conformance "Small:IShade=0" -o out.spv
spirv-val --target-env vulkan1.2 out.spv
```

Measured 2026-11-29 on `v2026.22`, at `-O0` and `-O1`:

| Declaration and read | `slangc` | `spirv-val` |
|---|---|---|
| `ConstantBuffer<Outer> gO;`, `gO.p.surface` | exit 0, no output | **fails**: `Result Type does not logically match the Operand type` |
| `ParameterBlock<Outer> gO;`, `gO.p.surface` (win-x64) | exit 0, no output | **fails**, the same error |
| `StructuredBuffer<Outer> gO;`, `gO[0].p.surface` | exit 0 | passes |

The output hashes of the constant-buffer and structured-buffer forms are identical
on win-x64 and linux-x64.

## When to remove the check

The check is the refusal behind `SlangProgram.Spirv`, backed by
`src/Ahjo.Vulkan.Slang/Internal/SlangMismatchedCopy.cs`. It comes out only when a
Slang release **pinned** in `Directory.Build.props` emits valid modules for
**both** commands above: the first reproducer's and the second family's. If only
one family is fixed, keep the check. In the change that removes it:

- delete `Internal/SlangMismatchedCopy.cs` and its call in
  `SlangProgram.Spirv`;
- in `tests/Ahjo.Vulkan.Slang.Tests/SlangGenerationTests.cs`, delete
  `MismatchedCopy_UnitCases` (with the `Module` helper),
  `Spirv_ReadOfAnInterfaceFieldFromReadWriteMemory_IsRefused` and
  `Spirv_AnInterfaceInANestedStructOfABlock_IsRefused`;
- keep `Spirv_ReadOnlyOrUntouchedInterfaceMemory_Emits`,
  `Spirv_TheAlternativesTheMessageNames_Emit` and the fixtures;
- removing the check also stops refusing copies of buffer arrays sized by a
  specialization constant. Delete
  `Spirv_ACopyOfASpecializationSizedBufferArray_IsRefused` (keep its fixture,
  `SpecializationSizedArrayCopy`), run that module through `spirv-val`, and if it
  is still invalid, move the shape to the package README's list of invalid output
  that is handed out.
