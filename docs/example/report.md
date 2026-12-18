# C# AST change review

Structural risk report, not a proof of behavioral equivalence. Build and tests remain required.

Contract risks: 2; review findings: 2; informational: 1.

| Level | Change | Source | Declaration | Reason |
| --- | --- | --- | --- | --- |
| contract-risk | added | OrderService.cs | Store.IOrderService.CanCheckout(:decimal) | Interface member added; existing implementers may break. |
| review | implementation-changed | OrderService.cs | Store.OrderService.CalculateTotal(:decimal) | Implementation AST changed; run relevant tests and review behavior. |
| info | added | OrderService.cs | Store.OrderService.CanCheckout(:decimal) | Declaration added; check overload resolution and new behavior. |
| contract-risk | signature-changed | OrderService.cs | Store.OrderService.DiscountPercent | Declaration contract changed (types, modifiers, attributes, defaults, or accessors). |
| review | file-changed | OrderService.cs | OrderService.cs | File AST changed; also check imports, directives, top-level code and declaration order. |
