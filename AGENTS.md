# Repository instructions

Guidance for contributors and coding agents working in the Unphased
Nights plugin repository. It covers the engineering principles and external
maintainer requirements that govern every change, the repository layout, and
where the authoritative documentation lives. The implementation contracts for
`src/` are in [src/AGENTS.md](src/AGENTS.md); the plugin architecture is
described in [docs/PLUGIN-ARCHITECTURE.md](docs/PLUGIN-ARCHITECTURE.md).

Use [feature scope](CONTRIBUTING.md#feature-scope) to plan changes and review the evidence for each affected host path.

## Engineering principles

Maintainer-defined policy for every change in this repository:

- Verify actual implementation through production entry points, executed
  code, effective compilation inputs, dependency relationships, build
  configuration and runtime evidence. Historical filenames, comments and
  documentation alone are not verification.
- Name and organise production components according to their current
  responsibilities. Avoid unnecessary dependencies on experimental or
  diagnostic structures.
- Maintain one authoritative implementation of shared functionality, with
  reproducible, versioned dependency consumption. Never keep divergent copies.
- Preserve scientific accuracy, rendering quality, supported functionality
  and regression coverage. Do not introduce redundant implementations,
  dependencies or fallback paths without demonstrated need and approval.
- Obtain maintainer approval before materially changing accepted
  architectural decisions.

## Architecture documentation

The plugin architecture is documented in [docs/PLUGIN-ARCHITECTURE.md](docs/PLUGIN-ARCHITECTURE.md). It is self-contained and plugin-scoped: it describes the implemented production source, build inputs and runtime behaviour of this repository and makes no cross-product architectural claims. Product-level statements for the wider Unphased product are maintained outside this repository; do not restate or compete with them here. Keep the document aligned with actual production behaviour when source, build inputs or runtime contracts change, record proposed-but-unimplemented consolidation explicitly as proposals, and keep inbound links and anchors resolving after any rename or retitle. Volatile release or publication status belongs in task records and the changelog, not in architecture documents.

## N.I.N.A. maintainer requirements

Enduring requirements from the N.I.N.A. maintainer review of the plugin
submission. They are external requirements and bind every release:

- Complete public production source, including the native renderer and
  required supporting components, browsable at the release tag.
- Independent public build, testing, packaging and contribution without
  access to private applications, benchmarks, infrastructure or backlog
  records.
- Release traceability: every release tag resolves to the exact public source
  revision, and shipped binaries carry build provenance resolvable through
  SourceLink.
- Dependency minimisation and verified host assembly compatibility for every
  shipped package.
- Complete licensing, attribution and provenance coverage, including
  third-party notices and redistributed licence texts.
- Installed-host qualification supporting the declared minimum N.I.N.A.
  version, plus regression validation against the host version recorded in
  the release notes.
- Strict public/private repository isolation: no private operational
  information, records or indexes in the public repository or its history.

Where an external maintainer requirement and a maintainer principle overlap,
the stricter governs.

## Repository layout

- `src/UnphasedNina/` — WPF and host integration.
- `tests/UnphasedNina.Tests/` — plugin regression suite.
- `tools/` — Core package generation, validation and dock checks.
- Sibling `unphased-core` — calculations, scene, native renderer and shared verification.
- `build/` — build props/targets and release packaging (`Build-Release.ps1`).
- `docs/` — release, verification and changelog documentation.

## Build and test

Prepare the sibling Core checkout as in [Build from source](README.md#build-from-source). From the plugin root:

```powershell
dotnet build UnphasedNina.slnx
dotnet test UnphasedNina.slnx
```

The standard test commands and build requirements are documented in
[README.md](README.md#build-from-source). The contribution workflow is in
[CONTRIBUTING.md](CONTRIBUTING.md); release packaging is in
[docs/RELEASING.md](docs/RELEASING.md).

## Documentation map

- [README.md](README.md) — product overview, features, build from source.
- [CONTRIBUTING.md](CONTRIBUTING.md) — build, test and contribution workflow.
- [docs/PLUGIN-ARCHITECTURE.md](docs/PLUGIN-ARCHITECTURE.md) — plugin architecture.
- [src/AGENTS.md](src/AGENTS.md) — implementation contracts for `src/`.
- [docs/RELEASING.md](docs/RELEASING.md) — maintainer release procedure.
- [docs/PLUGIN-VERIFICATION.md](docs/PLUGIN-VERIFICATION.md) — verification checks.
- [CHANGELOG.md](CHANGELOG.md) — release history.

## Test integrity

Tests live in the public `tests/` tree and must be runnable from a fresh
clone without private infrastructure. Verification of shared actions runs
in the Core checkout through `tools/ReferenceHost`. Night-calculation accuracy is gated against
reference golden values in `tests/UnphasedCore.Tests/NightAccuracyTests.cs`.
Do not reference private applications, benchmark harnesses or private task
records from public tests or documentation.