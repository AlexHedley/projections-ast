# Projections AST for .NET 10

A Roslyn/C# 14 prototype inspired by [GitHub Next Projections](https://github.com/githubnext/projections):
extract deterministic structural snapshots, compare revisions, and review the
changes rather than a noisy text diff. It also emits Projections `graph/v0` for
the existing graph viewer. No application build or application code execution
is needed to extract an AST.

**This detects structural review risks, not whether a change is definitely safe.**
Use compilation, tests, and compiler-backed API compatibility checks alongside it.
Projections already provides `dotnet-public-api` for exported APIs; this tool
complements it by tracking implementation ASTs, including private members.

## Install the global tool

Run .NET project commands from `src/` so `global.json` selects the intended
SDK. With the .NET 10 SDK installed, build the package from this checkout and
install it from the local package directory:

```sh
cd src
dotnet pack Projections.Ast/Projections.Ast.csproj --configuration Release --output ../artifacts/packages
dotnet tool install --global Projections.Ast --version 0.1.0 --source ../artifacts/packages
projections-ast --help
```

The installation above uses the package you built locally. The
[release workflow and Trusted Publishing setup](docs/publishing.md) enable
NuGet.org releases after the external publisher policy is configured. Once a
version is published, install it with
`dotnet tool install --global Projections.Ast --version <published-version>`.
No NuGet.org publication is performed by this change.
The .NET global tools directory must be on your
`PATH` (typically `~/.dotnet/tools` on Linux/macOS); open a new shell if needed.
The installed tool requires the .NET 10 runtime. To remove it, run
`dotnet tool uninstall --global Projections.Ast`.

## Run

See the [worked example and generated report](docs/example/README.md) for a
before-and-after review.

```sh
# Each directory is a separate checkout of the code you want to compare.
projections-ast snapshot ../before before.json
projections-ast snapshot ../after after.json
projections-ast compare before.json after.json --output review.md
```

For development, run `dotnet test Projections.Ast.slnx --configuration Release`
from `src/`. NuGet package versions are centrally managed in
`src/Directory.Packages.props`.

Snapshots ignore whitespace and comments but retain token boundaries, literal
spelling, signatures, bodies, attributes, accessors, initializers, imports,
directives, and top-level code. Git checkouts use tracked and nonignored
untracked C# files; plain directories skip `.git`, `bin`, `obj`, `node_modules`,
`artifacts`, and `TestResults`. Missing files, malformed snapshots, and C# syntax
errors fail explicitly rather than returning an empty success.

| Finding | Meaning |
| --- | --- |
| `contract-risk` | An externally visible declaration changed or disappeared, or an externally visible interface member was added. Conservative: not every such change is breaking. |
| `review` | An implementation, internal declaration, existing file AST, or source ordering changed. Relevant tests and human review are needed. |
| `info` | A declaration or file was added. Additions can still affect overload resolution and behavior. |

`compare` supports `--format markdown|json|svg|html`, `--output FILE`, and
`--fail-on review|contract|none`. The default `review` policy fails on review
findings and contract risks; `contract` fails only on contract risks; `none`
is advisory. Exit codes are **0** for policy passed, **1** for review required,
and **2** for input/extraction failure. A zero exit code is not a safety guarantee.
The self-contained SVG places before and after declarations side by side,
highlighting added, removed, contract-risk, and implementation changes. It does
not require a browser application or external assets.
Use `--format html --output review.html` for a self-contained interactive
viewer with **Diff**, **Side by side**, **Animated**, and **Swipe** modes. Open
the HTML file in a browser; no server or network access is required. The HTML
contains the snapshots and can expose source paths and declaration signatures.
It is a standalone viewer inspired by Projections, not a Projections renderer
plugin. Snapshots store implementation hashes, not method bodies; the viewer
can flag an implementation change but cannot display the changed body.

For conditional compilation, append `--define SYMBOL` (repeatable) to **both**
snapshot commands. Compare each relevant build configuration separately.

## Automatic pull request review

For another repository, copy the
[consumer workflow](docs/workflows/ast-projection.yml) and follow the
[setup guide](docs/publishing.md#add-projection-review-to-another-repository).
It installs the published NuGet tool and generates projection artifacts without
building the examined application.

The included [workflow](.github/workflows/ast-review.yml) builds/tests on pushes
and pull requests. For PRs it extracts the base and head with the same review
tool, uploads both snapshots and Markdown/SVG/interactive HTML reports, adds a job summary, and
fails when structural review is needed. It reads the target sources without
building those revisions. Make the `review` check required in branch protection
if you want an enforced gate; this repository does not configure branch protection.

The policy intentionally blocks implementation changes until reviewed, rather
than claiming an AST change is a proven regression. Change the workflow's
`--fail-on` setting to `contract` or `none` for a less strict/advisory rollout.
Changes to the review tool/policy itself still need review.

## Projections viewer

With Projections installed, build the extractor in the checkout that supplies
the projection definition first, then run:

```sh
(cd src && dotnet build Projections.Ast/Projections.Ast.csproj --configuration Release)
projections show -p csharp-ast --trust
projections view show -p csharp-ast --trust --open
projections compare main..HEAD -p csharp-ast --definition head --trust
```

The included definition uses `--no-build` so stdout contains only the extraction
JSON. It requires prebuilt Release output **in the definition's checkout**;
rebuild there when switching definitions or use a published executable for
CI/isolated Projections environments. The adapter reads the examined
`repository.root`, honors `repository.project`, `repository.files.file`, and
repository-relative `repository.scope`,
and emits source-file/declaration entities with containment edges. Projections'
default graph comparison displays changes; the standalone `compare` command
provides the risk classification and gate.

See [analysis boundaries](docs/README.md) before using the results as a review check.