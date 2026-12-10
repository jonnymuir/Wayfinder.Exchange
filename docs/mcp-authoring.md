# Authoring with an agent (MCP)

`Wayfinder.Exchange.Mcp` serves MCP tools that let an AI agent do the work a person does: look at the
extract, look at the new system, draft the mapping, run it and refine it. The engine never calls a
model; agents only edit the files.

## Starting it from an agent

`wayfinder-exchange mcp` serves the tools over standard input and output, so an agent's host starts it
like any local MCP server. Nothing listens on the network: the host that started it is its only caller.

```json
{
  "mcpServers": {
    "wayfinder-exchange": {
      "command": "wayfinder-exchange",
      "args": ["mcp", "/work/juggling-club", "--extract", "/secure/juggling-club/extract"],
      "env": { "CLUB_TARGET": "Server=...;Database=...;..." }
    }
  }
}
```

| Option | What it does |
|---|---|
| `<workspace folder>` | The folder holding `workspace.yaml`. It must pin this version of Exchange, or the server does not start |
| `--extract <folder>` | The extract's folder, when it is kept outside the workspace ([where the extract is](onboarding.md#onboarding)) |
| `--target-env <VARIABLE> --tables <table,table>` | The environment variable holding the new system's connection string, and the tables `inspect_target_schema` may show. Given together or not at all |
| `--allow-raw-values` | Lets a tool return raw values when the agent asks for them. Off unless the operator gives it ([data leaving the system](#data-sent-to-an-agent-is-data-leaving-the-system)) |

Give the scratch database's connection, never production's: an agent authors against a rehearsal.

## Serving it from a host

A host serves the same tools over HTTP in its own process:

```csharp
builder.Services.AddExchangeMcp(options =>
{
    options.WorkspaceRoot = "/srv/onboarding";   // the folder holding workspace.yaml
    options.ExtractFolder = "/secure/extract";   // optional: the extract, when it is kept outside the workspace
    options.AllowRawValues = false;
});
builder.Services.AddSingleton<ITargetSchemaProvider>(new SqlServerTargetSchema(connectionString, ["people", "memberships"]));
app.MapExchangeMcp(authorizationPolicy: "OnboardingAuthors");
```

`MapExchangeMcp` is deny by default: it needs an authenticated caller, or the named policy, and a host
must pass `allowAnonymous: true` to open it. `inspect_target_schema` reads the host's
`ITargetSchemaProvider`: `SqlServerTargetSchema` reads the new system's tables from its database, and
`FixedTargetSchema` takes them in code.

## Onboarding tools

These work in the host's [onboarding workspace](onboarding.md), the same files a person sees in the
[mapping workbench](workbench.md), so an agent's changes and a person's land in the same YAML.

| Tool | What it does |
|---|---|
| `inspect_target_schema` | The new system's tables and columns: each column's type, and whether it must have a value |
| `profile_extract` | Every file of an onboarding's extract, profiled with values masked, and **suggested joins**: a column whose values (nine in ten or more) are found in another file's unique, complete column is very likely a reference to it. Works before any onboarding exists: name the onboarding still to be written (or none, when the server has `--extract`), and every `.csv` and `.tsv` in the extract folder is profiled, each named as the onboarding's `files` will name it |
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
as `exchange-docs://calculation-language`, from the copy that ships inside `Wayfinder.Calculations`. The
server's instructions tell a connecting agent the order to work in.

## Data sent to an agent is data leaving the system

Profiles and runs show values masked, keeping their shape: each digit becomes `9`,
each capital `A` and each small letter `a`, so `QQ123456A` reads as `AA999999A` and `31/03/2026` as
`99/99/9999`. That is enough to write a pattern or a date format. An agent can ask for raw values with
`includeRawValues`, and gets them only if the host sets `AllowRawValues`.
