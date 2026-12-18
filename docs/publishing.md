# Publishing and consuming the tool

## NuGet Trusted Publishing

The repository's `.github/workflows/publish-nuget.yml` runs when a GitHub release
is published. It tests, packs, and smoke-tests the tool, then publishes the
exact package artifact from a separate job using `NuGet/login@v1`. Only that
job can request an OIDC token. There is no stored NuGet API key.

Before publishing, configure these external prerequisites:

1. On NuGet.org, sign in to the account that owns (or will publish)
   `Projections.Ast`, and configure a GitHub Actions Trusted Publishing policy.
   Specify owner **AlexHedley**, repository **projections-ast**, workflow filename
   **publish-nuget.yml**, and environment **nuget**. The package ID must be
   available to that account; configuring this workflow does not reserve it.
   Select the correct individual/organization policy owner, restrict the package
   glob to **Projections.Ast**, and allow publishing new versions (and publishing
   new packages for the initial release).
2. In this repository, create the GitHub environment **nuget**. Add an
   environment variable **NUGET_USER** containing that NuGet account's username.
   Configure required reviewers and allowed release tags as appropriate. Keep
   the environment name identical to the NuGet policy.
3. Publish a GitHub release with a tag such as **v0.1.0** or
   **v0.2.0-preview.1**, pointing at reviewed code containing the workflow.
   The tag supplies the package version; it overrides the project's default.

No policy or environment has been created automatically, and this change does
not publish a package. After approval, the publishing job exchanges its GitHub
OIDC token for a short-lived NuGet API key and uses it only for the push. The
job does not check out or execute the release's application code.

NuGet versions are immutable: an already-published version causes the push to
fail rather than silently skip it. Correct the issue and release a new version.
Prerelease tags create prerelease packages. Artifact retention follows GitHub's
repository settings. A workflow run can still execute repository code during
testing/packing, so restrict who may create releases and approve publishing.

Reference: [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)
and [NuGet/login](https://github.com/NuGet/login).

## Add projection review to another repository

Copy [`workflows/ast-projection.yml`](workflows/ast-projection.yml) into your
repository as `.github/workflows/ast-projection.yml`. Set `AST_TOOL_VERSION` to
an actual published version. Once this tool is on NuGet.org, no tool source
checkout or build is required.

The sample installs the pinned tool from NuGet.org, checks out exact PR base
and head revisions (including public fork heads), and reads their C# sources
without building or executing them. It uses `pull_request`, not
`pull_request_target`, with read-only repository permissions and no publishing
credentials. Private fork access depends on the repository's Actions settings.

The downloadable **csharp-ast-projection** artifact contains before/after
snapshots, Projections-compatible `graph/v0` extractions, and Markdown, SVG, and
interactive HTML reviews. Download `review.html` and open it locally for Diff,
Side by side, Animated, and Swipe views. The Markdown report also appears in the
job summary. These artifacts include source-derived paths and signatures;
keep them within your repository's intended access boundary.

This is advisory: `--fail-on none` does not fail for structural findings, but
extraction and installation errors still fail the job. For an enforced check,
add a final `compare ... --fail-on review` step after artifact generation and
make the job required in branch protection. Use `--fail-on contract` if only
conservative public-contract risks should block. Build and regression tests
remain necessary; AST review is not a safety guarantee.

For conditional compilation, append the same `--define SYMBOL` options to
both snapshot commands. For the graph extractions, add
`"projection": {"definition": {"inputs": {"defines": ["SYMBOL"]}}}` to each
extract request. Repeat for relevant configurations. The sample compares all
nonignored C# files, not project-evaluated compile items.
