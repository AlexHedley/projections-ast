# Analysis boundaries

The extractor parses source with Roslyn's C# 14 parser on .NET 10. It does **not**
evaluate a solution/project, bind symbols, load package references, run generators,
or compile the application. It must not be presented as semantic equivalence
checking or a complete public API compatibility analyzer.

## What the snapshots capture

Each file contains a hash of its ordered token stream and directives, plus
declarations with stable identities **within the file**, normalized signatures,
implementation hashes, approximate external visibility, and source lines.
Namespaces, nested types, generic arity, parameter types and modifiers distinguish
declarations/overloads. Partial declarations sharing an identity in one file are
combined deterministically. Methods, constructors, properties/accessors, fields,
events, delegates, operators, enum members, records, and nested types are included.
Local functions/lambdas are part of their containing implementation.

Type hashes cover the type header, not child member bodies. This prevents a
private implementation edit from appearing to change the public type contract.
Executable bodies and nonconstant initializers are excluded from signatures;
constant/enum values remain part of their signatures. File hashes also detect
imports, assembly attributes, directives, top-level statements, and ordering
changes that would otherwise be missed by declaration-only extraction.

Signature changes on public/protected declarations are conservative contract
risks. Additions to visible interfaces are also risks, including default
implementations that may actually be compatible. Moves/renames appear as
removals plus additions, so harmless file moves can require review. Field
declarations with multiple variables are grouped, not modeled independently.
Adding an entirely new interface does not imply that existing implementers broke.

## Important gaps

- No call graph, resolved dependencies, impact propagation, control-flow
  equivalence, runtime guarantees, or proof that tests cover a changed path.
- No project-derived defines, nullable settings, compilation diagnostics,
  generated APIs, implicit constructors, record-synthesized members, or
  framework-specific resolution. Visibility is syntax-derived, not authoritative.
- Only the selected preprocessor branches are parsed as declarations. Inactive
  branch text is tracked conservatively, so formatting inside disabled text can
  require review. Supply the same `--define` options to both snapshots and repeat
  for all relevant configurations. Those options are not inferred from `.csproj`.
- Non-C# changes (`.csproj`, package versions, configuration, SQL, assets, etc.)
  are outside the snapshot, even though they can break the application.
- Added overloads, extension methods, new types, and declaration changes that
  alter binding can break callers without being classified as contract risks.
  Existing-file AST changes still trigger the default `review` policy.
- The graph uses containment edges only; it does not imply resolved calls.
  Extraction is deterministic for the same source file set and define set.
- C# 14 extension blocks are tracked by file/type ASTs, not modeled as
  individually bound extension-member contracts.

## Recommended review stack

Keep this AST check as an explainable structural signal. Run `dotnet build` and
the relevant tests against the actual target project/configuration. For library
compatibility use Projections' existing `dotnet-public-api` extractor with
`api-compatibility`, or .NET package validation/ApiCompat. For behavior, add
focused regression, integration, and contract tests appropriate to the change.

The Projections integration implements the documented protocol v0 request and
`graph/v0` extraction shape. It supports in-place/materialized/workspace roots,
uses the provided revision file list where available, and does not support
git-object mode (which has no filesystem root). Missing sources and symlinks in
explicit file lists are errors. It never builds or executes the *examined*
application; the review executable itself must already be built and trusted.
Set `inputs.defines` in the projection definition to a string array for the
selected preprocessor configuration; the adapter reads it from
`request.projection.definition.inputs`.

Upstream references:
[extractor contract](https://github.com/githubnext/projections/blob/main/docs/contracts/extractors.md),
[graph schema](https://github.com/githubnext/projections/blob/main/docs/reference/schemas/graph.md),
[compiler-backed .NET API extractor](https://github.com/githubnext/projections/blob/main/docs/builtins/extractors/dotnet-public-api.md).
