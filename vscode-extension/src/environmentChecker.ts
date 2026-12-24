import * as vscode from 'vscode';
import { execFile } from 'child_process';

export type CheckStatus = 'checking' | 'installed' | 'missing';

export interface PrerequisiteResult {
  id: string;
  label: string;
  status: CheckStatus;
  version?: string;
  fixUrl: string;
  fixLabel: string;
}

let cache: PrerequisiteResult[] | undefined;

export function clearCache(): void {
  cache = undefined;
}

export async function runAllChecks(): Promise<PrerequisiteResult[]> {
  if (cache) { return cache; }
  const results = await Promise.all([checkCopilot(), checkNodeJs(), checkDotnet(), checkGit()]);
  cache = results;
  return results;
}

async function checkCopilot(): Promise<PrerequisiteResult> {
  const base = { id: 'copilot', label: 'GitHub Copilot', fixUrl: 'vscode:extension/GitHub.copilot', fixLabel: '安裝 GitHub Copilot' };
  try {
    const models = await vscode.lm.selectChatModels({ vendor: 'copilot' });
    if (models.length > 0) {
      return { ...base, status: 'installed', version: models[0].family };
    }
  } catch { /* not available */ }
  return { ...base, status: 'missing' };
}

async function checkNodeJs(): Promise<PrerequisiteResult> {
  const base = { id: 'node', label: 'Node.js', fixUrl: 'https://nodejs.org/en/download', fixLabel: '下載 Node.js' };
  try {
    const version = await execCommand('node', ['--version']);
    return { ...base, status: 'installed', version: version.trim() };
  } catch {
    return { ...base, status: 'missing' };
  }
}

async function checkDotnet(): Promise<PrerequisiteResult> {
  const base = { id: 'dotnet', label: '.NET 10 SDK', fixUrl: 'https://dotnet.microsoft.com/download/dotnet/10.0', fixLabel: '下載 .NET 10 SDK' };
  try {
    // 可能同時安裝多個版本，因此用 --list-sdks 找 10.x，而非只看預設版本
    const sdks = await execCommand('dotnet', ['--list-sdks']);
    const versions = [...sdks.matchAll(/^(10\.\S+)/gm)];
    if (versions.length > 0) {
      return { ...base, status: 'installed', version: versions[versions.length - 1][1] };
    }
  } catch { /* not available */ }
  return { ...base, status: 'missing' };
}

async function checkGit(): Promise<PrerequisiteResult> {
  const base = { id: 'git', label: 'Git', fixUrl: 'https://git-scm.com/downloads', fixLabel: '下載 Git' };
  try {
    const version = await execCommand('git', ['--version']);
    return { ...base, status: 'installed', version: version.trim().replace('git version ', '') };
  } catch {
    return { ...base, status: 'missing' };
  }
}

function execCommand(command: string, args: string[]): Promise<string> {
  return new Promise((resolve, reject) => {
    execFile(command, args, { timeout: 10000, shell: true }, (error, stdout) => {
      if (error) { reject(error); } else { resolve(stdout); }
    });
  });
}
