# Example AST review

The [before](before/OrderService.cs) and [after](after/OrderService.cs) versions
of an order service demonstrate an interface addition, a public property type
change, a changed calculation, and an added implementation. The
[generated report](report.md) shows the resulting contract risks, review
findings, and informational additions.

For the interactive visualization, download
[`comparison.html`](comparison.html) and open it in a browser. Use the mode
buttons to switch between unified diff, side-by-side, animation, and swipe.
The animation timeline advances through findings; swipe uses a draggable,
keyboard-accessible slider. GitHub displays HTML as source rather than running
it, so download the file or regenerate it locally. The report embeds the
snapshots; treat it as source-derived data.

![Side-by-side AST projection of the order service changes](comparison.svg)

The [SVG projection](comparison.svg) is generated from the same snapshots and
findings as the report. It shows unchanged declarations as well as added and
modified ones; dashed cards mark declarations absent on one side. Colors and
labels indicate review status rather than proving whether behavior broke.

To reproduce from the repository root, first [install the global tool](../../README.md#install-the-global-tool):

```sh
mkdir -p artifacts
projections-ast snapshot docs/example/before artifacts/example-before.json
projections-ast snapshot docs/example/after artifacts/example-after.json
projections-ast compare artifacts/example-before.json artifacts/example-after.json --output docs/example/report.md --fail-on none
projections-ast compare artifacts/example-before.json artifacts/example-after.json --format svg --output docs/example/comparison.svg --fail-on none
projections-ast compare artifacts/example-before.json artifacts/example-after.json --format html --output docs/example/comparison.html --fail-on none
```

`--fail-on none` writes the report without failing the command. Omit it to use
the default `review` policy, which writes the same report and exits with code 1
for this example. Findings identify potential risks; they do not prove a
regression or that unchanged code behaves correctly.
