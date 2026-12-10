import { execFileSync, spawn, type ChildProcess } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { cpSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import path from 'node:path';

/**
 * Everything the walkthrough needs, started off camera: a throwaway SQL Server holding the new system's
 * tables, a copy of the juggling club workspace with an agent's first-draft mapping (three realistic
 * mistakes in it), and the mapping workbench pointed at both.
 */
const repo = path.resolve(process.cwd(), '../..');
export const outputDir = path.join(process.cwd(), 'demo-output');
const workspace = path.join(outputDir, 'workspace');
export const mappingFile = path.join(workspace, 'incumbents', 'oldclub', 'mapping.yaml');
export const draftMappingFile = path.join(outputDir, 'draft-mapping.yaml');
const container = 'exchange-demo-sql';
const port = 14334;
const password = `Demo-${randomBytes(12).toString('hex')}!a1`;
const connection = `Server=127.0.0.1,${port};Database=club;User Id=sa;Password=${password};TrustServerCertificate=True;Encrypt=False`;
let workbench: ChildProcess | undefined;

function replace(file: string, from: string, to: string): void {
  const text = readFileSync(file, 'utf8');
  if (!text.includes(from)) throw new Error(`${file} has no '${from}' to replace.`);
  writeFileSync(file, text.replace(from, to));
}

function sql(args: string[]): void {
  execFileSync('docker', ['exec', container, '/opt/mssql-tools18/bin/sqlcmd', '-C', '-b', '-S', 'localhost', '-U', 'sa', '-P', password, ...args], { stdio: 'ignore' });
}

async function startDatabase(): Promise<void> {
  execFileSync('docker', ['rm', '-f', container], { stdio: 'ignore' });
  execFileSync('docker', ['run', '-d', '--name', container, '-e', 'ACCEPT_EULA=Y', '-e', `MSSQL_SA_PASSWORD=${password}`, '-p', `${port}:1433`, 'mcr.microsoft.com/mssql/server:2022-latest'], { stdio: 'ignore' });
  for (let attempt = 0; ; attempt++) {
    try {
      sql(['-Q', 'SELECT 1']);
      break;
    } catch (error) {
      if (attempt > 90) throw error;
      await new Promise(resolve => setTimeout(resolve, 2_000));
    }
  }

  execFileSync('docker', ['cp', path.join(workspace, 'new-system', 'schema.sql'), `${container}:/tmp/schema.sql`], { stdio: 'ignore' });
  sql(['-Q', 'CREATE DATABASE club']);
  sql(['-d', 'club', '-i', '/tmp/schema.sql']);
}

/** The juggling club as an agent's first draft might have it: no source_system, a lower-case status, untidied postcodes. */
function prepareDraftWorkspace(): void {
  // Only this walkthrough's own files: demo-output also holds the agent-run walkthrough's.
  rmSync(workspace, { recursive: true, force: true });
  mkdirSync(outputDir, { recursive: true });
  cpSync(path.join(repo, 'docs', 'examples', 'juggling-club'), workspace, { recursive: true });
  replace(mappingFile, `      source_system: "'OldClub'"\n`, '');
  replace(mappingFile, `      status:    "'Active'"`, `      status:    "'active'"`);
  replace(mappingFile, '      postcode:  upper(trim(postcode))', '      postcode:  postcode');
  replace(path.join(workspace, 'onboardings', 'juggling-club', 'onboarding.yaml'), 'memberships: { grade: Advanced }', 'memberships: { grade: Advanced, status: Active }');
  cpSync(mappingFile, draftMappingFile);
}

async function startWorkbench(): Promise<string> {
  const onboarding = path.join(workspace, 'onboardings', 'juggling-club', 'onboarding.yaml');
  workbench = spawn('dotnet', ['run', '--project', path.join(repo, 'src', 'Wayfinder.Exchange.Cli'), '-c', 'Release', '--no-build', '--',
    'workbench', onboarding, '--port', '5195', '--target-env', 'EXCHANGE_DEMO_TARGET'], { env: { ...process.env, EXCHANGE_DEMO_TARGET: connection } });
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

/** Starts the stack and returns the workbench's address, token included. */
export async function startDemoStack(): Promise<string> {
  execFileSync('dotnet', ['build', path.join(repo, 'src', 'Wayfinder.Exchange.Cli'), '-c', 'Release'], { stdio: 'ignore' });
  prepareDraftWorkspace();
  await startDatabase();
  return startWorkbench();
}

export function stopDemoStack(): void {
  workbench?.kill();
  execFileSync('docker', ['rm', '-f', container], { stdio: 'ignore' });
}

/** The real difference between the draft mapping and the mapping as the walkthrough left it. */
export function mappingDiff(): string {
  try {
    execFileSync('git', ['diff', '--no-index', '--no-color', '-U0', draftMappingFile, mappingFile], { encoding: 'utf8' });
    return '';
  } catch (error) {
    const diff = String((error as { stdout?: string }).stdout ?? '');
    return diff.split('\n').filter(line => /^[+-] /.test(line) || /^[+-]\s{2,}/.test(line)).join('\n');
  }
}
