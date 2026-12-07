# Authoring with an agent (MCP)

`Wayfinder.Exchange.Mcp` serves MCP tools that let an AI agent do the work a person does: look at the
extract, look at the new system, draft the mapping, run it and refine it. The engine never calls a
model; agents only edit the files.

```csharp
builder.Services.AddExchangeMcp(options =>
{
    options.WorkspaceRoot = "/srv/onboarding";   // the folder holding workspace.yaml
    options.AllowRawValues = false;
});
app.MapExchangeMcp(authorizationPolicy: "BlueprintAuthors");
```

`MapExchangeMcp` is deny by default: it needs an authenticated caller, or the named policy, and a host
must pass `allowAnonymous: true` to open it. Saved blueprints go to the host's
`IMappingBlueprintStore`, in memory unless it registers its own, and `inspect_target_schema` reads the
host's `ITargetSchemaProvider`. The [reference app](reference-app.md) serves it at `/exchange/mcp`.

## Onboarding tools

These work in the host's [onboarding workspace](onboarding.md), the same files a person sees in the
[mapping workbench](workbench.md), so an agent's changes and a person's land in the same YAML.

| Tool | What it does |
|---|---|
| `profile_extract` | Every file of an onboarding's extract, profiled with values masked, and **suggested joins**: a column whose values (nine in ten or more) are found in another file's unique, complete column is very likely a reference to it. Works before a mapping exists |
| `read_workspace_file`, `write_workspace_file` | Read and write a source profile, mapping or onboarding. Only `.yaml` inside the workspace; an extract is never changed |
| `run_onboarding` | Runs the onboarding, writing nothing to the new system: the run record and the rows that would not load (their codes, and messages only when raw values are allowed) |
| `describe_target_table` | One target table: what fills each column now, and everything a column's expression can use: the source row's fields (with the file's header and type), fields of the file it belongs to (`members.firstName`), the onboarding's constants, references to other tables' rows (`people(memberNo)`), and every calculation function with its arguments and what it does. The same names the workbench offers a person as completions |
| `set_target_column`, `add_target_column`, `remove_target_column` | Changes, adds or removes one column and runs again; written only if the onboarding still fits, changing only that line of the mapping file |

An extract over 20MB is large. `profile_extract` profiles a large file from its first 100,000 rows,
and says so with `firstRowsOnly`. `run_onboarding` and the column tools run a large extract as a sample
of its members, the same sample the [workbench](workbench.md#a-large-extract) shows, and say so with
`sample` (how many members of how many). The record they return then leaves out control totals and
reconciliations, which count the whole extract.

The guide is served as `exchange-docs://onboarding`, and the calculation language every column is written in
as `exchange-docs://calculation-language`, from the copy that ships inside `Wayfinder.Calculations`.

## Mapping blueprint tools

For a single file without a workspace:

| Tool | What it does |
|---|---|
| `profile_file` | Each sheet's first rows, the row most likely to hold the headers, and per column the filled count, the kinds its values read as (integer, decimal, dates, text), distinct count, longest value and samples |
| `inspect_target_schema` | The target's tables and columns |
| `validate_mapping_blueprint` | Every problem with a draft, each with its code and path; see [the codes](mapping-blueprints.md#blueprint-validation-codes) |
| `simulate_mapping_blueprint` | Runs a draft over the sample without writing anything: status, summary, and every issue with its cell |
| `list_mapping_blueprints`, `read_mapping_blueprint` | The saved blueprints |
| `save_mapping_blueprint` | Saves a draft that validates, at a version higher than any saved version of its key |

The [mapping blueprint reference](mapping-blueprints.md) is served as the resource
`exchange-docs://mapping-blueprints`, and the server's instructions tell a connecting agent the order
to work in.

## Data sent to an agent is data leaving the system

Profiles and simulation results show values masked, keeping their shape: each digit becomes `9`,
each capital `A` and each small letter `a`, so `QQ123456A` reads as `AA999999A` and `31/03/2026` as
`99/99/9999`. That is enough to write a pattern or a date format. An agent can ask for raw values with
`includeRawValues`, and gets them only if the host sets `AllowRawValues`. Sample files are limited to
`MaxFileBytes`, 10 MB by default.
