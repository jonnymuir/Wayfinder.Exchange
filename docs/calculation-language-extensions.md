# Proposal: extending the Wayfinder calculation language

Exchange uses Wayfinder's calculation language for every row-level expression. To do that it needs
text and date functions the language does not have, and the people who use the packages need a safe
way to add functions of their own. This is a proposal for changes in
[Wayfinder](https://github.com/jonnymuir/Wayfinder), not in this repo: the language is shared, so
it changes in one place.

## What the language is today

- A total, side-effect-free expression grammar with `decimal` arithmetic, strings and booleans.
- Ten built-in functions (`if`, `min`, `max`, `clamp`, `abs`, `floor`, `round`, `pow`, `lookup`,
  `matches`) in a `switch` inside `CalculationEvaluator`.
- A second runtime in the browser (`wayfinder-calculations.js`) for live form previews, never
  trusted for a decision.
- One golden fixture file that both runtimes must pass.
- Blueprints are untrusted input, so totality is a security property: an expression always
  terminates and touches nothing outside its scope.

Anything below must keep all of that true.

## Part 1: new built-in functions

Added to both runtimes, each with golden fixtures, in Wayfinder itself. These are general (a
GOV.UK form needs an age from a date of birth as much as a data feed does), so they are core,
not a pack.

### Text

| Function | Behaviour |
|---|---|
| `trim(s)`, `upper(s)`, `lower(s)` | Culture-invariant. `upper('i')` is `I` on every machine. |
| `len(s)` | Length in UTF-16 code units, which both runtimes share. |
| `left(s, n)`, `right(s, n)`, `mid(s, start, n)` | Out-of-range positions clamp, never throw. |
| `concat(a, b, ...)` | Joins text. `+` stays numeric only, so `1 + '1'` is still an error, not `'11'`. |
| `replace(s, find, with)` | Literal text, not a pattern. |
| `padLeft(s, n, ch)` | For fixed-width codes such as scheme numbers. |
| `startsWith`, `endsWith`, `contains` | Ordinal comparison. |
| `isBlank(x)`, `coalesce(a, b, ...)` | True for null or whitespace text; the first non-blank argument. |
| `number(s)`, `text(n, places)` | Strict, invariant parsing and formatting. `number('1,000')` is an error. |

### Dates

Dates become a fourth value kind (`DateOnly` in C#, a tagged `YYYY-MM-DD` value in the browser), so
comparison operators work on them and a date can never be mistaken for text.

| Function | Behaviour |
|---|---|
| `date(y, m, d)` | An invalid date is an error. |
| `parseDate(s, format)` | Strict, one format, invariant. `parseDate('31/02/2025', 'dd/MM/yyyy')` is an error. |
| `year(d)`, `month(d)`, `day(d)` | |
| `addDays`, `addMonths`, `addYears` | Month ends clamp: 31 January plus one month is 28 or 29 February. |
| `daysBetween(a, b)`, `wholeMonthsBetween(a, b)`, `wholeYearsBetween(a, b)` | `wholeYearsBetween(dateOfBirth, asAt)` is an age. |

There is no `today()`. It would make the same expression give different answers on different days.
The host passes the date as a value (a service field such as `asAt`), and Exchange passes the batch's
effective date. The result is then reproducible.

### Text-keyed tables

`lookup()` interpolates numeric tables. Add a table kind for code translation:

```yaml
tables:
  genderCode:
    match: exact
    values:
      M: Male
      F: Female
```

`lookup(genderCode, 'M')` returns `'Male'`. A missing key is an error, never a blank. Exchange's
declarative code lookups compile to these tables, so there is one table format, and Exchange adds
only the fallback policy (`fail`, `default` or `quarantine`) around it.

## Part 2: function packs, for package users

Some functions are domain-specific: a National Insurance number check, a pension scheme's own
reference format, an industry check digit. They should not live in Wayfinder's core, and users
should not have to fork it. A **function pack** is a set of functions a host installs as a NuGet
package and registers at startup.

### Shape

```csharp
public interface ICalculationFunction
{
    string Name { get; }                       // "uk.isNino"
    CalculationFunctionSignature Signature { get; }  // parameter kinds, return kind, variadic or not
    string Description { get; }                // for validation messages, the catalog and agents
    CalculationValue Invoke(ReadOnlySpan<CalculationValue> args);
}

public interface ICalculationFunctionPack
{
    string Name { get; }       // "uk"
    string Version { get; }    // semver; a change in behaviour is a major version
    IReadOnlyList<ICalculationFunction> Functions { get; }
}

services.AddWayfinderCalculationFunctions(new UkFunctionPack());
```

The evaluator takes an immutable `CalculationFunctionRegistry`, built once at startup from the core
functions plus the registered packs. The core functions move from the `switch` into the same
registry, so there is one dispatch path and built-ins are not special.

### Rules that keep the language safe

1. **Namespaced names.** A pack function is always `pack.name`. Bare names are reserved for core,
   so a future core function can never collide with an installed pack. The grammar already has
   dotted identifier paths; a call may now use one as its name.
2. **Values in, value out.** `Invoke` receives argument values only: no scope, no service provider,
   no clock, no I/O. Reference data a function needs belongs in the blueprint's `tables`, where it
   is versioned and visible, not in code.
3. **Total.** A function signals bad input with `CalculationException`. The evaluator turns any other
   exception into a `CalculationException` naming the function, so a defective pack fails one
   expression, never a whole batch or a request.
4. **Checked at authoring time.** Validation knows the registry, so an unknown function, a wrong
   argument count or a wrong argument kind is a validation error when the blueprint is saved, not
   a run-time surprise.
5. **Blueprints declare what they need.** A blueprint lists the packs and major versions it uses:

   ```yaml
   calculations:
     requires:
       - pack: uk
         version: 1
   ```

   Saving it on a host without that pack fails validation. Exchange records the pack versions with
   each batch's lineage, so a result can be reproduced exactly.
6. **Never loaded by name.** A blueprint can only call functions the host registered. Nothing in a
   blueprint can cause code to be loaded.

Purity cannot be proved in C#, so it is tested instead.

### Conformance kit

Wayfinder ships a small test helper. A pack author gives it the pack and a fixture file in the same
shape as `calculation-golden.json`, and it:

- runs every case and compares against the expected result,
- runs them again under several cultures (invariant, `en-GB`, `tr-TR`) and in parallel, and fails
  if any result differs,
- checks that every function has at least one fixture, and that every error case raises a
  `CalculationException`.

A pack that passes is deterministic in every way the kit can observe.

### The browser runtime

Wayfinder's live forms preview expressions in the browser. A pack either:

- ships a JavaScript module with the same functions, which the host serves next to
  `wayfinder-calculations.js`, and which runs the pack's fixtures in the existing Node conformance
  script, or
- declares itself **server-only**. Validation then flags any expression that uses it in a place the
  browser previews (a `showWhen`, a live calculation), and the page shows "calculated when you
  continue" instead of a preview.

Exchange only ever evaluates on the server, so its packs can be server-only.

### The catalog

The registry publishes a descriptor for every function: name, signature, description and examples
drawn from its fixtures. The same catalog serves validation messages, an MCP resource (so an agent
authoring a blueprint knows exactly which functions exist on this host), and the editor's
autocomplete through the generated TypeScript model.

## Order of work

1. Move the core functions into the registry, with no change in behaviour. The golden fixtures
   must stay green, which proves it.
2. Add the text functions, then the date value kind and functions, then text-keyed tables, each
   as its own pull request with fixtures in both runtimes.
3. Add pack registration, `requires`, the conformance kit and the catalog.

Exchange's Phase 1 can start in parallel: column typing, date formats and code lookups are declared
on columns, so the first CSV slice needs none of these functions. Exchange adopts each one as a
Wayfinder release ships it.

## Open questions

1. **Missing values.** Today a name absent from the scope is `Unknown name`, and a name present
   with a null value fails only when used as a number, boolean or text ("got nothing").
   `isBlank` and `coalesce` accept that null without changing any existing behaviour, and Exchange
   puts every mapped column in scope, with an empty cell as null. Whether `isBlank` should also
   accept an absent name is the open part: it would make a misspelt name silently blank, so the
   proposal is no.
2. **The first pack.** UK identifiers (National Insurance number, postcode, sort code) are a likely
   first pack. It should be written when a real feed needs it, not before.
