# The mapping workbench

A local page for seeing and changing an onboarding's mapping, column by column, with the effect of every
change visible straight away.

```bash
dotnet run --project src/Wayfinder.Exchange.Cli -- workbench \
  docs/examples/juggling-club/onboardings/juggling-club/onboarding.yaml [--extract <folder>] [--port 5190] [--target-env CLUB_TARGET]
```

`--extract` reads the extract from another folder, as `run` does
([where the extract is](onboarding.md#onboarding)). It prints the address to open, with a token in it. Each view re-reads the workspace from disk, and the page
checks every two seconds whether anything it shows has changed there (the files the onboarding reads, the
extract and the approved run), so a change made in an editor, by an agent through MCP, or by git shows up
on its own. It waits while you are typing in a box, an expression or a file. Text typed in the YAML view and
not saved is kept, and saving it is then refused rather than overwrite the change on disk.

## What it shows

- **Overview:** what is left before the onboarding can load, in the order it is best fixed, each item going
  to where it is fixed: required columns nothing fills, each kind of exception stopping members loading,
  each check that fails, and approving the run once it passes. When nothing is left, it says so. Below
  that, what is worth a look without stopping a load (extract columns nothing reads, which are often a
  missed mapping, and rows that load with a warning), then the extract's files flowing into the new
  system's tables, with how many rows of each would load.
- **Each table:** how its rows are made (one per row of which file, found again by which key, which id
  strategy), then every column with what fills it and three sample rows. Each sample shows the source
  values the column read and the value it produced, such as `firstName "Ada"` becoming `ADA`. With
  `--target-env`, each column also shows its type in the database and whether it is required.
- **Checks:** control totals, reconciliations group by group, and each worked example with every value it
  expects beside the value the run gave, those that differ marked, and a link to the member it follows.
- **Changes:** what the last change did ([below](#changes)).
- **Exceptions:** every problem, grouped by code, with how to fix each row ([below](#exceptions)).
- **Member:** one member by business key, everywhere they appear ([below](#a-member)).
- **Extract:** how the files appear to join (a column of one file whose values are found in another file's
  key column), each join marked when the source profile already declares it with `belongsTo`, and any the source
  profile already settles another way left out (two files keyed one to one each look like the other's parent); then each
  file's columns as the source profile reads them, with whether the mapping reads them, and as the extract
  holds them: how many cells are filled, what kinds they read as, how many distinct values, the longest,
  and a few values. Values are shown as they are, since the workbench runs on your machine; the MCP tools,
  whose answers go to an agent, mask them by default. A large file is profiled from its first rows.
  **Edit** beside a column changes how it is read: its header, type, formats (separated by `;`), pattern,
  lookup, and whether a value is required. The column's line in the source profile is rewritten as one
  `{ ... }` holding only what differs from the defaults, and nothing else in the file changes. As with a
  mapping edit, it is written only if the onboarding still fits, such as a lookup the source profile has.

With `--target-env`, a mapping that disagrees with the new system's schema (a required column nothing
fills, a column the database does not have) still opens: the problems are listed at the top of the
overview, the onboarding is shown as not passed, and you can fix them here, by adding the missing column
say. Any other problem, one that stops the onboarding running at all, is listed on its own until it is
fixed in the files.

## Changing a mapping

Every "filled by" box is Wayfinder's own calculation expression editor, the one its service blueprint
editor uses:

- **Completions** as you type, or with Ctrl+Space: the table's source fields (with the file's header and
  type), fields of the file its rows belong to (`members.firstName`), the onboarding's constants,
  references to other tables' rows (`people(memberNo)`), and every function in the language, each with what
  it does. Choosing a function fills in its arguments to tab through.
- **An error mark** at the exact character where an expression stops making sense.
- **A live preview:** while you type, the expression runs over the sample rows without saving, and the
  column's cells show what it would give. If it cannot run yet, the box says why.

Leave the box to save the change. You can also **Remove** a column (it asks first), or **Add a column** under a table (its
name field suggests, with `--target-env`, every column of the new system's table the mapping does not fill
yet, with its type, the required ones first). The workbench applies the
change to the mapping's text and runs the onboarding again:

- if the onboarding still fits, it writes the change to the mapping file and nothing else: a changed
  value in place, a new column on its own line after the table's last column, a removed column with its
  line (comments, order and layout are kept, so the git diff is one line), and shows the new samples,
  checks and exceptions;
- if it does not fit (an expression that reads a name it cannot see, say), it says why and leaves the
  file alone.

A change that makes a check fail is still written: seeing that is the point. Commit the mapping when you
are happy with it. A table whose columns are written in flow style (`columns: { a: x, b: y }`) is changed
in the file instead (`COLUMN_EDIT_REFUSED`), as is a column that is not there (`COLUMN_NOT_FOUND`).

## Changes

After a change is saved, the notice says how many rows it changed and how many checks moved, and
**Changes** lists it all, against two runs:

- **Since the run before:** every input, table count, issue count and check that moved, and every row
  added, removed, or changed in status or value, from what to what (such as `last_name: Fenwick →
  FENWICK`). The run before is the last one the workbench showed whose files were different, so running
  the same files again keeps the comparison. Previews and changes that were refused are not runs, so
  they are never compared with. The workbench remembers runs only while it is open.
- **Since the approved run:** every input, count and check that moved from `approved-run.json`. The
  approved run keeps only its record, so rows are not compared with it, and a sample of a large extract
  is not compared at all, since its counts are not the whole extract's.

## Exceptions

**Exceptions** groups the run's problems by code, so a person decides about each kind together: errors
first, then members held because a row of theirs has an error, then warnings. Each row says where it is
(an extract file or a new-system table), its source row, the member it belongs to, and what is wrong. A
group shows its first 50 rows.

Each row offers its fixes:

- **Override**, for a single value the incumbent holds wrongly: a problem with a source cell in a keyed
  file, or with a new-system column (or a rule on one) that reads exactly one column of the row it is made
  from, such as a date of birth before 1900 that is the member's mistyped `dateOfBirth`. Give the value as the extract would hold it, why (what shows the right value), and who decided.
  It is added to the onboarding as one more item of `overrides`, dated today, and nothing else in the file
  changes. It is written only if the onboarding still fits and the override applies to exactly one row. A
  cell already overridden is changed in the YAML view instead (`OVERRIDE_EXISTS`).
- **Fix the rule**, for a problem with how values are read or made: it opens the source profile or the
  mapping in the YAML view and says the line, such as `files.members.columns.grade` for an unknown grade
  code that the lookup should name, or `rules[0]` for a rule.

## A member

**Member** finds one member by the business key of a file that belongs to no other, such as `JC0004` in
`members`, or opens from a member named on an exception. A member and every row that belongs to them load
together, so this is the unit a person decides about. It shows:

- **in the extract**, their rows in every file, as read, with each row's problems, and each overridden
  cell marked with who decided it;
- **in the new system**, the rows they make in every table, each value beside the source values it was
  made from.

**Make this a worked example**, for a member who loads, adds an item to the onboarding's `examples`: the
member's key, and every value of each row made from their own row, references to other tables' rows aside.
From then on the onboarding must keep giving those values, so an example is taken from a real row rather
than typed in. It needs a name of its own, and nothing else in the file changes. In a large extract, only
members in the sample can be found.

## The YAML view

**Canvas** and **YAML** in the header switch between the screens and the files themselves. The YAML view
lists the files the onboarding reads (`workspace.yaml`, the onboarding, the mapping and the source
profile), each in Wayfinder's own YAML editor, with the last run's problems marked on their lines.

**YAML** beside a table or column on the canvas, or beside a source column on the Extract page, opens its
file in the YAML view with the cursor on its line, and **Fix the rule** on an exception does the same for
the rule behind it.

The file on disk is the only copy, and neither view keeps its own. A canvas edit changes only the lines it
touches, and the YAML view saves exactly the text typed, so switching between them never reformats a file
and a pull request shows only what changed. **Save** (Ctrl+S or Cmd+S) writes the file and runs again. A
save is refused, and nothing is written, when:

- the text is not well-formed YAML, or names a key the file does not have (`YAML_INVALID`, marked on its
  line);
- the file changed on disk since it was opened, perhaps by an agent, git or another editor
  (`FILE_CHANGED`): the view reloads it, so nobody's change is lost;
- it is not one of the files the onboarding reads (`FILE_NOT_EDITABLE`).

A save that stops the onboarding fitting is still written, with its problems marked: a larger change often
passes through such states on the way. Changes not yet saved are kept while you move between files, and
leaving the YAML view asks first.

## A large extract

An extract over 20MB is shown as a sample, so that every view and every preview takes a moment. The
sample is the first 1,000 members, every member an override or a worked example names, and every row
that belongs to them, however deep. Members are the rows of a file other files belong to. A small file
nothing belongs to, such as a list of schemes, is kept whole. A note at the top of the page says how
many members of how many the sample holds.

Control totals and reconciliations count the whole extract, so they are not shown for a sample, and a
sample passes when it runs, fits and its worked examples hold. A full `wayfinder-exchange run` checks
the rest.

The sample is taken once, in two passes over the extract, and kept until the extract, the source
profile or the onboarding changes; editing the mapping keeps it. For a 10,200,000-row extract the first
view took 7s, later views 1s, and a live preview 0.6s.

## Approval

**Approval** shows the run as a reviewer approves it: the version of Exchange that ran it, the commit its
files came from (and whether they are exactly as committed), and every input by SHA-256: the onboarding,
the mapping, the source profile and each extract file. **Save this run as the approved run** writes its run
record beside the onboarding as `approved-run.json`, which a load loads exactly
([loading what was approved](onboarding.md#loading-what-was-approved)). Commit it in the same pull request
as the files it ran, so reviewers approve the numbers and the rules together.

Once a run is approved, the view says whether the files have moved on from it, input by input, because a
load expecting it would then be refused. Only a run that passed can be approved, and not a sample of a
large extract: approve a full run instead, with `wayfinder-exchange run --out`.

## A walkthrough

[tests/e2e/demo](../tests/e2e/demo/README.md) records a narrated walkthrough of the workbench fixing an
agent's first-draft mapping against a real SQL Server.

## Who can use it

It listens only on 127.0.0.1, answers only requests addressed to this machine (so a web page elsewhere
cannot reach it through DNS rebinding), serves the page only with the session's token in its address, and
answers the API only with the token in a header, so another site open in the same browser cannot use it.
Values are shown as they are: the extract never leaves the machine.
