# A real agent run

Phase 7 of the [design brief](design-brief.md#5-phases) asked whether an agent can onboard a realistic extract
end to end using only Exchange's tools. It can. This records how that was tested, what the agent did, what
got in its way, and what changed because of it.

- How to run it again: [tests/agent-run](../tests/agent-run/README.md).
- A narrated walkthrough of a run, from what we asked to a person approving the agent's work:
  [tests/e2e/demo](../tests/e2e/demo/README.md).

## The test

**The scenario.** The Juggling Licence Office is moving its licence holders off its old case system,
JuggleBase, onto a new licensing service. It is set in the juggling world of the GOV.UK Design System's
examples, and every value is invented. It illustrates the kind of mess an extract brings; it is not a claim
that Exchange is proven in any particular industry.

The extract is synthetic but messy in the ways real ones are:

- 300 licence holders, 295 addresses, 1,231 skill assessments and 1,704 fee payments (one of them the
  suspense fee), in four files.
- A two-line banner above the holders file's headers.
- A tab-separated assessments file whose dates run year first.
- Longest runs written as counts (`1,234 catches`).
- Licence numbers and postcodes in mixed case and spacing.
- A discipline code the new service spells differently.
- An impossible date of birth (31 February) and one in 1880, both corrected by the licensing team.
- A status code, `XXX`, that only the handover note explains.
- A suspense-account fee that belongs to no licence holder.

The new service is four SQL Server tables with their own names, types and constraints. The agent was given a
brief and the office's handover note: the counts and fee totals, what the codes mean, the corrections, and
how the new service wants values written.

**The agent.** A fresh Claude Code session (`claude -p`, Opus 5.5) started from an empty folder. It had no
built-in tools except reading MCP resources, and only Exchange's MCP server: the workspace's files, the
extract (masked) and the new service's schema, with the connection string kept from it. It could not see the
disk, the database or this repository.

**The grading.** The agent's onboarding was run with `wayfinder-exchange run`, and its `result.json`
compared with `grading/expect.json`, which the agent never saw. There are 17 checks:

- the run passes;
- each table loads the right number of rows;
- the suspense fee does not load;
- chosen licence holders and rows have the right values after cleaning, including both corrected dates of
  birth.

A reference solution written by hand passes all 17.

## Runs 1 and 2: what the tools got wrong

The first two runs used an earlier version of this scenario: the same four kinds of file and the same kinds
of mess, about a different, made-up organisation.

**Run 1: all 17 checks held**, in 83 seconds, 20 turns and $0.66.

The agent took these steps:

1. It read both `exchange-docs://` documents and the new system's schema.
2. It profiled the extract.
3. It wrote the three files.
4. It fixed one YAML mistake and ran the onboarding until it passed.
5. Unprompted, it added a worked example for each correction, and rules checking its own clean-up.

It reported every override with its reason and who confirmed it, and said why the orphan row stays out. It
also named four things that got in its way:

| What got in the way | What changed |
|---|---|
| `profile_extract` failed with `NOT_FOUND` until an onboarding existed, though it said it works before a mapping does. The error also showed the host's absolute path. | `profile_extract` profiles every `.csv` and `.tsv` in the extract folder when the named onboarding is not written yet (or when none is named and the server has `--extract`). Each file is named as the onboarding's `files` should name it. Problems name files by their path in the workspace, never the machine's. |
| Distinct counts stopped at 1,000 without saying so, so thousands of unique ids looked like duplicates. | The profile gives the true count. The cap saved nothing, since the column's values are already in memory, and a large file is profiled from its first 100,000 rows anyway. |
| A comma in an unquoted value inside `{ }` gave "Property '...' not found on type PackageOverride". | The message now says which keys are allowed there. When the unknown key reads like the end of a sentence, it also says that a comma inside `{ }` ends a value. |
| Masked values meant it could not confirm which row the orphan was. | Unchanged. Masking is the default for data leaving the system, and the agent reasoned correctly from the totals. |

Setting up the run also found `wayfinder-exchange init --help` creating a folder called `--help`. Now
`--help` (or `-h`, or `help`) prints the usage, and an option where a file or folder goes is a usage
mistake.

**Run 2, after those changes: all 17 checks held**, in 59 seconds, 12 turns and $0.55. The agent profiled
the extract before writing anything, its first run of the onboarding passed, and no tool returned a problem.
It named two gaps in the calculation language:

- there is no way to write a date as text, so a reference built from a date pieces it together from `year`,
  `month` and `day`;
- there is no regular-expression replace, so cleaning a postcode repeats the same step three times.

## Run 3: the scenario as it is now

**All 17 checks held**, in 77 seconds, 16 turns, 15 tool calls and $0.63. The agent profiled the extract,
read the new service's tables, wrote the three files and ran them until they passed. It added rules checking
its clean-up and a worked example for each correction.

It named three things:

- raw values were refused when it asked, which is the host's policy working as designed;
- there is no row number, for a file with no id of its own;
- again, there is no regular-expression replace, and no way to name an intermediate value, so the postcode
  clean-up repeats itself.

## Run 4: with the language gaps closed

Wayfinder 0.32 added `formatDate` and `replaceMatches`, and Exchange adopted them. **All 17 checks held**,
in 166 seconds, 28 turns, 27 tool calls and $1.33. The agent used both: `formatDate` for the assessments'
reference, and `replaceMatches` for licence numbers, names and postcodes.

It took longer because it went looking for trouble, and found some. As a test, it keyed every skill
assessment on its holder alone, so most rows shared a key, and the run still passed: at load, those rows
would have overwritten each other. Now rows of one table that share a key are each an error
(`TARGET_KEY_DUPLICATE`) and hold their licence holder, so a key that is not unique cannot pass. The check
keeps a table's keys as hashes only while the table is filled, and costs about 5% on a run of 960,000 rows.

It also named three smaller things, noted rather than changed:

- a long tool result could not be read whole;
- a column the onboarding still refers to cannot be removed until the onboarding is changed first;
- the guides do not say that a `.tsv` file is read as tab-separated.

## What it shows, and what is next

An agent with only these tools went from a raw extract and a schema to an onboarding that passes its controls
and loads exactly the right rows, in about a minute and well under a dollar. It recorded every decision a
reviewer needs: the overrides and who confirmed them, the codes, and what stays out and why. The workspace it
left is the same three files a person would write, ready for the workbench and a pull request.

The two language gaps were closed upstream in Wayfinder 0.32, with golden fixtures in both runtimes, not in
Exchange: `formatDate` and `replaceMatches`. A row number and named intermediate values are noted, not
planned.

Phase 8, onboarding a Prism tenant, is next. It needs a real incumbent extract to shape it.
