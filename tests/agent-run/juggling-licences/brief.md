# Onboard the Juggling Licence Office's licence holders

You are moving the Juggling Licence Office's licence holders from its old case system, JuggleBase, into the
new juggling licensing service, using only the Wayfinder Exchange tools (the `exchange` MCP server and its
documents). You cannot see the files on disk or the database other than through those tools.

The workspace is already set up: `workspace.yaml` is there, and the extract is in the extract folder the
tools read. Write:

- the source profile at `incumbents/jugglebase/source.yaml`;
- the mapping at `incumbents/jugglebase/mapping.yaml`;
- the onboarding at `onboardings/juggling-licences/onboarding.yaml`, keyed `juggling-licences`.

Use `inspect_target_schema` for the new service's tables: `licence_holder`, `holder_address`,
`skill_assessment` and `fee_payment`. Read the `exchange-docs://` documents before you start.

You are done when the onboarding runs, its control totals hold, and every row that should load does. Then
reply with a short report: what you decided and why, every override and its reason, anything that will not
load and why, and anything about the tools that got in your way.

## The office's handover note

> Files sent: `holders.csv` (the first two lines are a banner; the headers are on line 3), `addresses.csv`,
> `assessments.tsv` (tab separated) and `fees.csv`. Dates are day/month/year except in `assessments.tsv`,
> which uses year-month-day. Longest runs are written as counts of catches, such as 1,234 catches.
>
> Counts: 300 licence holders, 295 addresses, 1,231 skill assessments, and 1,703 fee payments totalling
> £90,210.00 in licence fees and £1,730.00 in late fees. The totals leave out R001704, a suspense-account
> item for H99999, who is not a licence holder: it is not to be moved.
>
> Statuses: ACT is Active, LAP is Lapsed, SUS is Suspended. XXX was used for licences surrendered before
> 2010; the office treats them as Lapsed.
>
> Disciplines: BAL is Balls, CLB is Clubs, RNG is Rings, DIA is Diabolo, and U where it was never recorded,
> which the new service records as Unknown.
>
> Known corrections, confirmed by the licensing team (S. Rahman) on 28 November 2026:
> H00031's date of birth is 13/02/1971, and H00105's is 03/04/1980.
>
> The new service wants licence numbers as nine characters, upper case, no spaces; names without stray
> spaces; longest runs as whole numbers; and postcodes in upper case with a single space before the last
> three characters. The office code is NORTH.
