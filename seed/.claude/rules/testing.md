---
paths:
  - "tests/**"
  - "factory/tests/**"
---

# Tests

<!-- Seeded by mpaulosky/workshop's apply.sh, and this repository's to edit. The Workshop's builder writes tests to
     these rules and its code reviewer grades by them. Add this repository's test folders to `paths`. -->

The edge cases to cover and the kinds of test are in `factory/docs/testing.md`; this file wins on which test project and
which tools to use.

## Conventions

<!-- The test projects and what each covers, the test framework, assertion and mocking libraries, and any setup a test
     needs (containers, browsers, settings). -->

- Place each test in the test project that mirrors the code it covers, in the folder and namespace that mirror the
  code's.
- Name tests `MethodUnderTest_Scenario_ExpectedResult`.
- Mark every test with `// Arrange`, `// Act` and `// Assert`, even when a section is empty.
- One behavior per test. Use a parameterized test instead of near-identical ones.
- Write the failing test first for new behavior and bug fixes.
- Keep tests deterministic: no sleeps, an injected clock instead of the system's, and no dependence on test order.
- Aim for at least 80% line coverage, and treat any untested new behavior as unfinished whatever the number says.

## What a test proves

A test proves its criterion only if it fails when that behavior breaks. Before committing one, break the code it covers
and watch it fail.

- **The expected value comes from outside the code**: a literal, a worked example or the spec, never recomputed the way
  the code computes it.

  ```csharp
  // Bad: repeats the code's sum, so a wrong sum passes too
  decimal expected = order.Lines.Sum(line => line.Price * line.Quantity);
  order.Total.Should().Be(expected);
  // Good: the spec's number
  order.Total.Should().Be(42.50m);
  ```

- **Assert the exact value**: not a substring, not a pattern something else on the page also matches, and not just
  "not null".

  ```csharp
  // Bad: any "Paid" on the page passes
  cut.Markup.Should().Contain("Paid");
  // Good: the one cell
  cut.Find("tr[data-order-id='1001'] [data-column='status']").TextContent.Should().Be("Paid");
  ```

- **Verify through the public interface**: ask the way a caller would, never through private state, reflection or a
  side channel.

- **Test doubles only at the system's edges**: substitute the outside services and the clock. The app's own types
  (handlers, validators, caches) run for real.

- **A fake honours every input the criterion is about**: a fake that ignores an input can't prove the code sends it.

- **Assert outcomes, not calls**, unless the call is the behavior: an outside call made, or never made.

  ```csharp
  // Bad: proves a call happened, not that the order is now paid
  await payments.Received(1).ChargeAsync(OrderId, Arg.Any<CancellationToken>());
  // Good: what a caller sees afterwards
  (await orders.FindAsync(OrderId, TestContext.Current.CancellationToken)).Status.Should().Be(OrderStatus.Paid);
  ```

The examples show the line that matters: a whole test still has its `// Arrange`, `// Act` and `// Assert` sections.
