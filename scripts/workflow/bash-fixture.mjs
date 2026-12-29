import { spawnSync } from 'node:child_process'
import { join } from 'node:path'

// Git for Windows can read CRLF checkouts with igncr. Resolve the executable before
// applying the fixture's isolated PATH, so a missing shell cannot masquerade as a failed assertion.
export function runTestBash(command, args, options) {
  const windows = process.platform === 'win32'
  const bash = windows ? process.env.GIT_BASH || join(process.env.ProgramFiles, 'Git', 'bin', 'bash.exe') : '/bin/bash'
  const flags = windows ? ['-o', 'igncr'] : []
  const result = spawnSync(bash, [...flags, '-c', command, ...args], { encoding: 'utf8', ...options })
  if (result.error) throw result.error
  return result
}
