import { execFileSync, spawn, type ChildProcess } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { cpSync, existsSync, mkdirSync, readFileSync, rmSync } from 'node:fs';
import path from 'node:path';

/**
 * Everything the agent-run walkthrough needs, made off camera. A real agent run of the juggling licences scenario
 * (scripts/agent-run/run.sh: Claude with only the Exchange MCP server, then graded), or, to rehearse without
 * spending anything, an earlier run's folder named by AGENT_RUN_DIR. Then a throwaway SQL Server holding the
 * new system's tables, and the mapping workbench opened on the workspace the agent wrote.
 */
const repo = path.resolve(process.cwd(), '../..');
export const outputDir = path.join(process.cwd(), 'demo-output');
const scenario = path.join(repo, 'tests', 'agent-run', 'juggling-licences');
const container = 'exchange-agent-demo-sql';
const port = 14335;
const password = `Demo-${randomBytes(12).toString('hex')}!a1`;
const connection = `Server=127.0.0.1,${port};Database=newsystem;User Id=sa;Password=${password};TrustServerCertificate=True;Encrypt=False`;
let workbench: ChildProcess | undefined;

/** One tool call the agent made, in order. */
export interface AgentCall { tool: string; detail: string }

/** What the transcript and the grading say about the run. */
export interface AgentRun {
  folder: string;
  workspace: string;
  model: string;
  seconds: number;
  turns: number;
  costUsd: number;
  calls: AgentCall[];
  grade: { held: number; of: number };
  /** The agent's reply, its first paragraph: what it says it did, in its own words. */
  opening: string;
  /** The graded run's record: its controls, worked examples, overrides and issues. */
  record: RunRecord;
}

export interface RunRecord {
  passed: boolean;
  overridesApplied: number;
  issuesByCode: Record<string, number>;
  targets: { table: string; rows: number; wouldLoad: number }[];
  checks: { controls: { name: string; reconciled: boolean }[]; examples: { name: string; passed: boolean }[] };
}

function runAgent(): string {
  const folder = path.join(outputDir, 'agent-run');
  rmSync(folder, { recursive: true, force: true });
  // run.sh exits 1 when a grading check fails; the walkthrough then stops before recording anything.
  execFileSync(path.join(repo, 'scripts', 'agent-run', 'run.sh'), ['juggling-licences', folder], { stdio: 'inherit' });
  return folder;
}

/** A fresh copy of an earlier run, so nothing a rehearsal does (approving the run, say) carries into the next take. */
function rehearsal(earlier: string): string {
  const folder = path.join(outputDir, 'agent-run');
  rmSync(folder, { recursive: true, force: true });
  mkdirSync(outputDir, { recursive: true });
  cpSync(earlier, folder, { recursive: true });
  return folder;
}

/** A short, readable account of a call: which file it wrote or read, which onboarding it ran. */
function detailOf(input: Record<string, unknown>): string {
  return String(input.path ?? input.onboarding ?? input.uri ?? input.table ?? '');
}

/** One line of the transcript: the CLI's stream of events. */
interface TranscriptEvent { type: string; subtype?: string; model?: string; message?: { content: { type: string; name?: string; input?: Record<string, unknown> }[] } }

export function readAgentRun(folder: string): AgentRun {
  const events: TranscriptEvent[] = readFileSync(path.join(folder, 'transcript.jsonl'), 'utf8').split('\n').filter(Boolean).map(line => JSON.parse(line));
  const model = events.find(e => e.type === 'system' && e.subtype === 'init')?.model ?? '';
  const result = (events.find(e => e.type === 'result') ?? {}) as Record<string, unknown>;
  const calls: AgentCall[] = events.filter(e => e.type === 'assistant').flatMap(e => e.message!.content)
    .filter(part => part.type === 'tool_use')
    .map(part => ({ tool: String(part.name).replace('mcp__exchange__', ''), detail: detailOf(part.input ?? {}) }));
  const reply = String(result.result ?? '');
  const opening = reply.split(/\n\s*\n/).map(p => p.trim()).find(p => p && !p.startsWith('#')) ?? '';
  const graded = /(\d+) of (\d+) checks hold/.exec(readFileSync(path.join(folder, 'grade.txt'), 'utf8'));
  if (!graded) throw new Error(`${folder} has no grading.`);
  return {
    folder,
    workspace: path.join(folder, 'workspace'),
    model,
    seconds: Math.round(Number(result.duration_ms) / 1000),
    turns: Number(result.num_turns),
    costUsd: Number(result.total_cost_usd),
    calls,
    grade: { held: Number(graded[1]), of: Number(graded[2]) },
    opening,
    record: JSON.parse(readFileSync(path.join(folder, 'run', 'run.json'), 'utf8')),
  };
}

function sql(args: string[]): void {
  execFileSync('docker', ['exec', container, '/opt/mssql-tools18/bin/sqlcmd', '-C', '-b', '-S', 'localhost', '-U', 'sa', '-P', password, ...args], { stdio: 'ignore' });
}

async function startDatabase(): Promise<void> {
  execFileSync('docker', ['rm', '-f', container], { stdio: 'ignore' });
  execFileSync('docker', ['run', '-d', '--name', container, '-e', 'ACCEPT_EULA=Y', '-e', `MSSQL_SA_PASSWORD=${password}`, '-p', `127.0.0.1:${port}:1433`, 'mcr.microsoft.com/mssql/server:2022-latest'], { stdio: 'ignore' });
  for (let attempt = 0; ; attempt++) {
    try {
      sql(['-Q', 'SELECT 1']);
      break;
    } catch (error) {
      if (attempt > 90) throw error;
      await new Promise(resolve => setTimeout(resolve, 2_000));
    }
  }

  execFileSync('docker', ['cp', path.join(scenario, 'new-system', 'schema.sql'), `${container}:/tmp/schema.sql`], { stdio: 'ignore' });
  sql(['-Q', 'CREATE DATABASE newsystem']);
  sql(['-d', 'newsystem', '-i', '/tmp/schema.sql']);
}

async function startWorkbench(run: AgentRun): Promise<string> {
  const onboarding = path.join(run.workspace, 'onboardings', 'juggling-licences', 'onboarding.yaml');
  workbench = spawn('dotnet', ['run', '--project', path.join(repo, 'src', 'Wayfinder.Exchange.Cli'), '-c', 'Release', '--no-build', '--',
    'workbench', onboarding, '--extract', path.join(run.folder, 'extract'), '--port', '5194', '--target-env', 'EXCHANGE_DEMO_TARGET'],
    { env: { ...process.env, EXCHANGE_DEMO_TARGET: connection } });
  return new Promise((resolve, reject) => {
    let output = '';
    workbench!.stdout!.on('data', chunk => {
      output += String(chunk);
      const url = /is at (http\S+)/.exec(output)?.[1];
      if (url) resolve(url);
    });
    workbench!.on('exit', code => reject(new Error(`The workbench stopped (${code}): ${output}`)));
  });
}

/** Runs the agent (or reuses AGENT_RUN_DIR), starts the stack, and returns the run and the workbench's address. */
export async function startAgentRunStack(): Promise<{ run: AgentRun; url: string }> {
  execFileSync('dotnet', ['build', path.join(repo, 'src', 'Wayfinder.Exchange.Cli'), '-c', 'Release'], { stdio: 'ignore' });
  const folder = process.env.AGENT_RUN_DIR ? rehearsal(process.env.AGENT_RUN_DIR) : runAgent();
  if (!existsSync(path.join(folder, 'workspace', 'onboardings', 'juggling-licences', 'onboarding.yaml'))) throw new Error(`${folder} holds no agent run.`);
  const run = readAgentRun(folder);
  await startDatabase();
  return { run, url: await startWorkbench(run) };
}

export function stopAgentRunStack(): void {
  workbench?.kill();
  execFileSync('docker', ['rm', '-f', container], { stdio: 'ignore' });
}
