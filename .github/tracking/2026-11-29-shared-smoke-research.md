# Shared smoke directory: research

## Outcome and baseline

The operator wants both Harbor smoke fixtures and their future run evidence
separate from the DeepSWE and WharfSWE benchmark jobs, with .NET as the default.
Today `smoke --tasks` defaults to `./smoke-tasks` and output defaults to
`./jobs` (`src/wharf/Command/CommandTree.cs:905`). Running from a suite
therefore writes smoke evidence into that suite's jobs tree. This establishes
the path problem, not an observed scoring error or a measured speedup.

The Go and .NET fixtures currently have separate single-task dataset manifests
(`deep-swe/smoke-tasks/dataset.toml:1`,
`wharf-swe/smoke-tasks/dataset.toml:1`). Smoke loads all task directories, then
selects the first matching dataset entry, or uses `--include`; without a
manifest it falls back to task ID order (`src/wharf/Smoke/SmokeService.cs:51`,
`:165`). The loader discovers immediate child task directories
(`src/wharf/Task/HarborTaskLoader.cs:22`). Smoke retains the usual run
pipeline and K=N=P=1 (`src/wharf/Smoke/SmokeService.cs:72`, `:98`).

## Recommendation and constraints

Move both unchanged task directories to `smoke/smoke-tasks/`, with a shared
dataset manifest listing .NET first and Go second. Run smoke from `smoke/`, so
the existing relative CLI defaults naturally write to `smoke/jobs/`; select
Go explicitly with `--include smoke-go`. This avoids a global change to smoke
defaults or a new selection rule for custom datasets. The existing ignore rule
already covers every `jobs/` directory (`.gitignore:3`).

Existing tests and instructions reference the former locations
(`tests/wharf.Tests/SmokeServiceTests.cs:149`,
`tests/wharf.Tests/WharfAppTests.cs:341`,
`tests/wharf.Tests/DockerAgentImagePreparerTests.cs:204`,
`tests/wharf.Tests/ClaudeCliDockerTests.cs:24`,
`tests/wharf.Tests/CodexCliDockerTests.cs:26`,
`README.md:64`, `docs/Continuous-Agent-Improvement.md:656`).
The run-discovery test must explicitly select Go once both tasks share a root.
Keep task payloads byte-for-byte unchanged and do not move or rewrite historical
jobs, benchmark tasks, or tracking records.

Alternatives not selected: changing only output paths leaves duplicate fixture
locations; running at repository root creates root-level `jobs` and
`smoke-tasks` rather than a contained smoke workspace; changing the CLI's
global default could disrupt custom callers. A paid/live smoke run is not
needed to prove the layout or selection; live provider timing remains unknown.
