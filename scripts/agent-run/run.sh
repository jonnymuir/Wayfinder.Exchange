#!/usr/bin/env bash
# A real agent run (design brief, phase 7): a fresh agent onboards a synthetic extract end to end using only
# Wayfinder Exchange's MCP tools, then its onboarding is graded against what a correct one gives.
#
#   scripts/agent-run/run.sh [scenario] [output folder]
#
# It builds the CLI, makes a new workspace with `init`, keeps the extract outside it, starts a SQL Server
# container holding the new system's schema, and runs `claude -p` from an empty folder with no built-in tools
# except reading MCP resources, and only the `exchange` MCP server. The agent never sees the grading folder.
# Needs Docker, the .NET SDK, Node and the Claude Code CLI. Everything it writes is under the output folder.
set -euo pipefail

repo="$(cd "$(dirname "$0")/../.." && pwd)"
scenario="${1:-juggling-licences}"
here="$repo/tests/agent-run/$scenario"
out="${2:-$(mktemp -d "${TMPDIR:-/tmp}/exchange-agent-run.XXXXXX")}"
mkdir -p "$out"
chmod 700 "$out"
echo "Agent run of $scenario in $out"

dotnet build "$repo/src/Wayfinder.Exchange.Cli" -c Release -v quiet -nologo >/dev/null
cli="$repo/src/Wayfinder.Exchange.Cli/bin/Release/net10.0/Wayfinder.Exchange.Cli.dll"

workspace="$out/workspace"
extract="$out/extract"
dotnet "$cli" init "$workspace" >/dev/null
cp -R "$here/extract" "$extract"

# The new system: a throwaway SQL Server with the scenario's schema.
password="Agent-run-$(openssl rand -hex 8)"
container="exchange-agent-run-$$"
docker run -d --name "$container" -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=$password" -p 127.0.0.1::1433 \
  mcr.microsoft.com/mssql/server:2022-latest >/dev/null
trap 'docker rm -f "$container" >/dev/null 2>&1 || true' EXIT
sqlcmd=(docker exec "$container" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$password" -b)
until "${sqlcmd[@]}" -Q "SELECT 1" >/dev/null 2>&1; do sleep 2; done
"${sqlcmd[@]}" -Q "CREATE DATABASE newsystem" >/dev/null
docker cp "$here/new-system/schema.sql" "$container:/tmp/schema.sql" >/dev/null
"${sqlcmd[@]}" -d newsystem -i /tmp/schema.sql >/dev/null
port="$(docker port "$container" 1433/tcp | head -1 | sed 's/.*://')"
connection="Server=127.0.0.1,$port;Database=newsystem;User Id=sa;Password=$password;TrustServerCertificate=true"
tables="$(grep -oE '^CREATE TABLE [a-z_]+' "$here/new-system/schema.sql" | awk '{print $3}' | paste -sd, -)"

# Only the exchange server; its connection string goes through the environment, never the agent.
cat > "$out/mcp.json" <<JSON
{ "mcpServers": { "exchange": {
  "command": "dotnet",
  "args": ["$cli", "mcp", "$workspace", "--extract", "$extract", "--target-env", "AGENT_RUN_TARGET", "--tables", "$tables"],
  "env": { "AGENT_RUN_TARGET": "$connection" } } } }
JSON
chmod 600 "$out/mcp.json"

mkdir -p "$out/agent"
started=$(date +%s)
(cd "$out/agent" && claude -p "$(cat "$here/brief.md")" \
  --mcp-config "$out/mcp.json" --strict-mcp-config \
  --tools "ListMcpResourcesTool,ReadMcpResourceTool" --allowedTools "mcp__exchange,ListMcpResourcesTool,ReadMcpResourceTool" \
  --output-format stream-json --verbose --no-session-persistence --model "${AGENT_RUN_MODEL:-claude-opus-5-5}" \
  > "$out/transcript.jsonl") || echo "The agent stopped with an error; grading what it left."
echo "The agent took $(( $(date +%s) - started )) seconds."

onboarding="$workspace/onboardings/$scenario/onboarding.yaml"
if [ ! -f "$onboarding" ]; then
  echo "The agent wrote no onboarding at onboardings/$scenario/onboarding.yaml."
  exit 1
fi
dotnet "$cli" run "$onboarding" --extract "$extract" --out "$out/run" || true
node "$repo/scripts/agent-run/grade.mjs" "$out/run" "$here/grading/expect.json" | tee "$out/grade.txt"
exit "${PIPESTATUS[0]}"
