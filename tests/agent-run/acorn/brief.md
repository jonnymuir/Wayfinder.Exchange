# Onboard the Acorn Engineering Pension Scheme

You are onboarding a pension scheme's members from its incumbent administration system, PensionsPro, into
the new system, using only the Wayfinder Exchange tools (the `exchange` MCP server and its documents).
You cannot see the files on disk or the database other than through those tools.

The workspace is already set up: `workspace.yaml` is there, and the extract is in the extract folder the
tools read. Write:

- the source profile at `incumbents/pensionspro/source.yaml`;
- the mapping at `incumbents/pensionspro/mapping.yaml`;
- the onboarding at `onboardings/acorn/onboarding.yaml`, keyed `acorn`.

Use `inspect_target_schema` for the new system's tables: `member`, `member_address`, `salary_history` and
`contribution`. Read the `exchange-docs://` documents before you start.

You are done when the onboarding runs, its control totals hold, and every row that should load does. Then
reply with a short report: what you decided and why, every override and its reason, anything that will not
load and why, and anything about the tools that got in your way.

## The incumbent's handover note

> Files sent: `members.csv` (the first two lines are a banner; the headers are on line 3), `addresses.csv`,
> `salary.tsv` (tab separated) and `contributions.csv`. Dates are day/month/year except in `salary.tsv`,
> which uses year-month-day. Salaries are formatted as money, such as £34,500.00.
>
> Counts: 300 members, 295 addresses, 1,211 salary records, and 2,420 contributions totalling £90,659.47
> from members and £181,318.94 from the employer. The totals leave out T002421, a suspense-account item
> for AC99999, which is not a member: it is not to be migrated.
>
> Statuses: ACT is Active, DEF is Deferred, PEN is Pensioner. XXX was used for members who left before
> their benefits vested; the scheme treats them as Deferred.
>
> Sex is M or F, or U where it was never recorded; the new system records that as X.
>
> Known corrections, confirmed by the employer's HR team (S. Rahman) on 28 November 2026:
> AC00031's date of birth is 13/02/1971, and AC00105's is 03/04/1980.
>
> The new system wants National Insurance numbers as nine characters, upper case, no spaces; names without
> stray spaces; and postcodes in upper case with a single space before the last three characters.
> The scheme code is ACORN.
