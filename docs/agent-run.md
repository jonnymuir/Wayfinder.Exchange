# A real agent run

Phase 7 of the [design brief](design-brief.md#5-phases) asked whether an agent can onboard a realistic extract
end to end using only Exchange's tools. It can. This records how that was tested, what the agent did, what
got in its way, and what changed because of it. How to run it again is in
[tests/agent-run](../tests/agent-run/README.md), and a narrated walkthrough of a run, from what we asked to a
person approving the agent's work, is recorded by [tests/e2e/demo](../tests/e2e/demo/README.md).

## The test

**The scenario.** The Acorn Engineering Pension Scheme is leaving its incumbent, PensionsPro. Its extract is
synthetic but messy in the ways real ones are:

- 300 members, 295 addresses, 1,211 salary records and 2,421 contributions, in four files.
- A two-line banner above the members file's headers.
- A tab-separated salary file whose dates run year first.
- Salaries written as money (`£34,500.00`).
- National Insurance numbers and postcodes in mixed case and spacing.
- A sex code the new system spells differently.
- An impossible date of birth (31 February) and one in 1880, both corrected by the employer.
- A status code, `XXX`, that only the handover note explains.
- A suspense-account contribution that belongs to no member.

The new system is four SQL Server tables with their own names, types and constraints. The agent was given a
brief and the incumbent's handover note: the counts and money totals, what the codes mean, the corrections,
and how the new system wants values written.

**The agent.** A fresh Claude Code session (`claude -p`, Opus 5.5) started from an empty folder. It had no
built-in tools except reading MCP resources, and only Exchange's MCP server: the workspace's files, the
extract (masked) and the new system's schema, with the connection string kept from it. It could not see the
disk, the database or this repository.

**The grading.** The agent's onboarding was run with `wayfinder-exchange run`, and its `result.json`
compared with `grading/expect.json`, which the agent never saw. There are 17 checks:

- the run passes;
- each table loads the right number of rows;
- the suspense item does not load;
- chosen members and rows have the right values after cleaning, including both corrected dates of birth.

A reference solution written by hand passes all 17. An onboarding that leaves NI numbers and postcodes
uncleaned fails four.

## Run 1

**All 17 checks held**, in 83 seconds, 20 turns and $0.66.

The agent took these steps:

1. It read both `exchange-docs://` documents and the new system's schema.
2. It profiled the extract.
3. It wrote the three files.
4. It fixed one YAML mistake and ran the onboarding until it passed.
5. Unprompted, it added a worked example for each corrected date of birth, and rules that check the cleaned
   NI numbers and postcodes, so the cleaning is checked, not assumed.

Its report named the two overrides with their reasons and who decided. It explained why the orphan row
stays out, and noted that the five members without addresses match the note's count.

It also named four things that got in its way:

| What got in the way | What changed |
|---|---|
| `profile_extract` failed with `NOT_FOUND` until an onboarding existed, though it said it works before a mapping does. The error also showed the host's absolute path. | `profile_extract` profiles every `.csv` and `.tsv` in the extract folder when the named onboarding is not written yet (or when none is named and the server has `--extract`). Each file is named as the onboarding's `files` should name it. Problems name files by their path in the workspace, never the machine's. |
| Distinct counts stopped at 1,000 without saying so, so 2,421 unique transaction ids looked like duplicates. | The profile gives the true count. The cap saved nothing, since the column's values are already in memory, and a large file is profiled from its first 100,000 rows anyway. |
| A comma in an unquoted value inside `{ }` gave "Property 'per the PensionsPro handover note.' not found on type PackageOverride". | The message now says which keys are allowed there. When the unknown key reads like the end of a sentence, it also says that a comma inside `{ }` ends a value. |
| Masked values meant it could not confirm which transaction the orphan row was. | Unchanged. Masking is the default for data leaving the system, and the agent reasoned correctly from the totals. |

Setting up the run also found `wayfinder-exchange init --help` creating a folder called `--help`. Now
`--help` (or `-h`, or `help`) prints the usage, and an option where a file or folder goes is a usage
mistake.

## Run 2

After the changes, **all 17 checks held again**, in 59 seconds, 12 turns and $0.55. The agent profiled the
extract before writing anything, its first run of the onboarding passed, and no tool returned a problem. It
again added worked examples for the corrections, and rules for NI numbers, postcodes and joining before birth.

It named three things:

- **Raw values were refused when it asked.** That is the host's policy working as designed.
- **The calculation language has no way to write a date as text.** The salary record's reference needed the
  date pieced together from `year`, `month` and `day`, each padded.
- **There is no regular-expression replace.** Cleaning a postcode repeats the same step three times.

## What it shows, and what is next

An agent with only these tools went from a raw extract and a schema to an onboarding that passes its controls
and loads exactly the right rows, in about a minute and well under a dollar. It recorded every decision a
reviewer needs: the overrides and who confirmed them, the codes, and what stays out and why. The workspace it
left is the same three files a person would write, ready for the workbench and a pull request.

The two language gaps belong upstream in Wayfinder, with golden fixtures in both runtimes, not in Exchange:

- a date written as text, such as `text(date, 'yyyy-MM-dd')`;
- a regular-expression replace, with the language's regex timeout.

Phase 8, onboarding a Prism tenant, is next. It needs a real incumbent extract to shape it.
