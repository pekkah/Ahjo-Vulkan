# Upstream defect reports

Reduced repros and drafted reports for bugs that belong to an upstream project
rather than to this repo. Nothing here is compiled by the solution or run by CI —
these are documents plus the smallest program that reproduces the defect.

A file lands here when all of the following hold:

- the defect is in an upstream dependency (Slang, VMA, libktx, the Vulkan headers)
  rather than in our use of it;
- the repo carries a workaround whose only justification is that defect, so the
  workaround cannot be evaluated without it; and
- the repro is small enough to be worth keeping — the point is to re-run it
  against a new upstream version and find out whether the workaround can go.

The GitHub issue stays the tracking record (see #170 and #181); these files are
the evidence it points at. When a report is filed upstream, put the upstream
issue number in the tracking issue and in whatever `CLAUDE.md` rule documents the
workaround, so the next person to read the guard can find out whether it is still
needed.

| File | Upstream | Status |
|---|---|---|
| `slang-getbindingrangeimageformat-crash.{md,cpp}` | shader-slang/slang | Not filed. Tracked as #181. Guard: `SlangReflection.ImageFormatOf`. The incidental fix in PR [#11344](https://github.com/shader-slang/slang/pull/11344) was closed unmerged (2026-10-09). Its takeover [#13537](https://github.com/shader-slang/slang/pull/13537) merged 2026-10-15 with the null-safe helper and was reverted the next day ([#13712](https://github.com/shader-slang/slang/pull/13712)). The re-land, [#13987](https://github.com/shader-slang/slang/pull/13987), is open and null-safe but adds no existential test; see "Prior art upstream" in the report. Repro last re-run 2026-11-13 against the pinned `v2026.22`: still crashes on win-x64 (`0xC0000005`, 3/3) and on linux-x64 (SIGSEGV, 3/3). |
| `slang-singleton-conformance-opaque-bitcast.{md,slang}` | shader-slang/slang | Not filed. Tracked as #255. Guard: `SlangProgram.Spirv` / `SlangOpaqueBitcast`. Measured 2026-11-28 on the pinned `v2026.22`: a single conformance to a resource-carrying implementation emits invalid SPIR-V with no diagnostic. |
| `slang-rwstructuredbuffer-interface-copy.{md,slang}`, `slang-nested-struct-interface-copy.slang` | shader-slang/slang | Not filed. Tracked as #255. Guard: `SlangProgram.Spirv` / `SlangMismatchedCopy`. Measured 2026-11-28 on the pinned `v2026.22`: reading an interface-typed field from an `RWStructuredBuffer` element emits invalid SPIR-V (`OpCopyLogical`) with no diagnostic. A second family, an interface value in a struct nested inside a constant buffer (second source), was measured 2026-11-29; the guard comes out only when both are fixed. |

**#170 has no file here yet.** It tracks the `IComponentType::specialize`
segfault: an interface-typed `ParameterBlock`, crashing in
`Slang::legalizeTypes`. The process dies on `linux-x64` only. On `win-x64`
the same shape returns success and emits SPIR-V that fails `spirv-val`. The
sequence lives in the issue body. Its re-probes on 2026-11-06 against
`v2026.21` and on 2026-11-13 against `v2026.22` (both still crash; the impl
type must carry resources for it to reproduce) are recorded in
`src/Ahjo.Vulkan.Slang/CLAUDE.md` next to the guard. The earlier upstream check is in OPEN-4(c) of the issue-166 spec.

## Re-testing after a version bump

The Slang C++ repro builds against the pinned release archives the build already
downloads — see `native/slang/downloaded/<rid>/` for the headers and libraries,
and `Directory.Build.props` for the pinned version and its checksums. Build and
run instructions are in each report. A repro that stops crashing is the signal
that the corresponding workaround can be removed; delete the guard, keep a test
that exercises the previously fatal call, and bump the pin in the same change.

The `slang-singleton-conformance-opaque-bitcast` and
`slang-rwstructuredbuffer-interface-copy` repros compile nothing of ours: each
needs only the staged `slangc` (`native/slang/tool/<rid>/`) and `spirv-val`; the
second of those has two sources. Each report says what result retires its guard.
