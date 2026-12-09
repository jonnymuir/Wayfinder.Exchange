# Proposal: running an onboarding for real

Status: agreed, and steps 1 to 3 of [the plan](#how-we-get-there) are built: the tool apart from the data
([installing](../installing.md)), the workspace repository and approved loads
([onboarding](../onboarding.md#starting-a-workspace)). Step 4, the workbench, is next. It is phase 6 of the
[design brief](../design-brief.md#5-phases).

## The question

Exchange works today on one person's machine, with a workspace folder that holds the YAML files and the
extract side by side. To use it for a real onboarding, three questions need answers:

- Where do the workspace's files live, and who may change them?
- How does someone get the tooling, separate from any workspace and from the data?
- Where does it run, given that it reads personal data and writes to a production database?

## What it handles

Exchange is a short-lived, high-trust tool. A migration runs for weeks, a few people work on it, and
then it is done. While it runs, the tool holds three of the most sensitive things an organisation has:

- **The extract:** every member's personal data, from outside the organisation.
- **Run results:** the same data after mapping. `result.json` holds every row's values.
- **The target database's credentials:** write access to the new system's production tables.

The design keeps each of those in the one place it belongs, and keeps everything else free of them.

## Three things kept apart

| | What it is | Sensitivity | Lives |
|---|---|---|---|
| **Tooling** | The engine, the CLI, the MCP server, the workbench | None: it is code | A versioned, signed release |
| **Workspace** | The source profile, mapping and onboarding | Low for a source profile and a mapping; an onboarding holds some personal data (see below) | A git repository |
| **Data** | The extract, run results, the target database | High | Inside the data owner's boundary: never in git, never in a hosted service |

Today they are mixed: an onboarding names its extract files inside the workspace (`extract/members.csv`),
and nothing ties a run to the version of the tool that made it.

## The workspace is a git repository

Git already gives a migration most of the controls it needs.

**A pull request is the approval.** A changed mapping, a new rule and an override ("JC0004's date of
birth is 1987-02-14, decided by the data officer") are each a reviewed change, so change control and the
audit of who decided what come for free. Branch protection and a `CODEOWNERS` entry for each
`onboardings/<customer>/` folder mean nobody approves their own overrides.

**Only a reviewed commit loads.** A load refuses a working tree with uncommitted changes, or a commit not
on the protected branch, and writes the commit SHA into the run record and the lineage of every loaded
row. "Which approved version of the rules made this row?" then has an exact answer.

**Every pull request is checked without data.** CI runs a check that needs no extract: the three files
read and validate, every expression compiles against the mapping and the new system's columns, and a
policy fails a pull request that adds a data file, or a value shaped like a real National Insurance
number to a source profile or mapping. If the repository keeps a small synthetic sample, the worked
examples run against it too.

**Two repositories, split by reuse.** The workspace's files are already split by what each is reused for.
A source profile and a mapping describe an incumbent's export format and the new system's schema, with
no member data, so one shared repository can hold them for every onboarding from that incumbent. Each
customer's onboarding is its own repository with its own short access list.

**An onboarding holds some personal data.** Overrides carry corrected real values, and worked examples
quote real rows (names, dates of birth, email addresses). So a customer's onboarding repository is
classified like the extract: private, and readable only by the people working on that onboarding. That
is a rule, stated in the repository's README by `init`, rather than a claim that the repository is
clean. A later step may let a worked example assert on a masked value.

## Bring the tool to the data

Hosting Exchange as a service would mean every customer uploads their extract to it, and the service
holds network access and write credentials for every customer's database, usually behind someone
else's firewall. It would be the most sensitive system in every migration, for a job that runs for a
few weeks. So Exchange is not hosted.

The pattern instead is the one infrastructure-as-code tools use, with a runner inside the private
network:

| Infrastructure as code | Exchange |
|---|---|
| A repository of configuration | The workspace repository |
| `plan`: what would change, nothing written | `run` |
| `apply` | `run --load` |
| A reviewed plan is applied, and nothing else | A reviewed run record is loaded, and nothing else |
| An agent inside the private network runs the job | A runner inside the target's network runs the load |

The tool runs where the data already is, so connectivity is never Exchange's problem. If a hosted
control plane is ever wanted, the same pattern extends to it: runners poll outwards for jobs, so nothing
connects in to a customer's network. That is not part of this proposal.

## Two places it runs, one tool

**Design time: the analyst's machine,** or a virtual desktop inside the data owner's boundary. The
workbench and the MCP server run here, on the extract or a sample of it. The extract stays on that
machine. Only masked values reach an AI model, and whether raw values may be sent is the operator's
setting, never the agent's. A run here may load into a scratch database; production credentials never
reach this machine.

**Load time: a pipeline step on a runner inside the target's network:** a GitHub Actions self-hosted
runner, an Azure DevOps agent, or a container job. The step:

1. pulls the tool's container image, at the version the workspace pins;
2. checks out the approved commit, read-only;
3. mounts the extract read-only, from wherever the data owner put it;
4. reads the connection string from the platform's secret store, through `--target-env` as today;
5. writes the run record and results to a protected volume, never back to git.

The step is gated by an environment approval, so a cutover load needs a named approver, and the
production credential exists only in that environment's secrets.

**Load exactly the run that was approved.** The cutover runs `run --load --expect run.json`, and refuses
unless the extract's hashes and the three files' hashes match the run record that was reviewed. "We
approved these numbers, then loaded something else" cannot happen. A run record holds counts, hashes,
codes and check outcomes, and no row values, so it can be attached to the approval.

## Packaging

**One release, three forms:** the `wayfinder-exchange` dotnet tool, self-contained single-file binaries
for macOS, Windows and Linux that need no .NET, and a container image. Each is signed, with a software
bill of materials and build provenance, because a tool that reads personal data and holds production
credentials will be asked for them by the data owner's security team.

**The workspace pins the tool.** `workspace.yaml` names the tool version it needs, a run refuses another,
and the run record says which version ran. The same three files and extract give the same result only on
the same engine.

**The extract lives outside the workspace.** An onboarding names its files by role, and `--extract <dir>`
says where they are in this environment: a sample on a laptop, a read-only mount on a runner. The run
record's hashes still prove which files ran.

**`wayfinder-exchange mcp`** serves the MCP tools over standard input and output, so an agent host
connects with one line of configuration. Today the MCP tools are a library a host has to serve itself.

**`wayfinder-exchange init`** creates a workspace repository: a `.gitignore` for extracts and run output,
`CODEOWNERS`, the CI check workflow, a reference load pipeline, and a README saying how the repository is
classified.

## How we get there

1. **The tool apart from the data:** `--extract`, the tool's version pinned in `workspace.yaml` and
   written to the run record, `wayfinder-exchange mcp`, and the release as binaries and an image.
2. **The workspace repository:** a data-free `check` for CI with the data policy, `init`, and the commit
   SHA in run records and lineage.
3. **Approved loads:** a load refuses uncommitted changes, `--expect run.json`, and a reference pipeline
   with an environment approval.
4. **The workbench:** better views, including the run record as the thing a reviewer approves.

## Decisions

- Exchange is not hosted. It runs where the data is.
- The workspace is a git repository, and a pull request is how a change, including an override, is
  approved.
- A customer's onboarding repository holds personal data and is classified like the extract.
- Production credentials exist only on the runner that loads, never on an analyst's machine.
- A load loads exactly the run that was approved.
