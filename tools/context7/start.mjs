// Start from a trusted checkout. Keep setup output off MCP's stdout.
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const dir = fileURLToPath(new URL('.', import.meta.url));
const pkg = new URL('./node_modules/@upstash/context7-mcp/package.json', import.meta.url);
const read = url => JSON.parse(readFileSync(url, 'utf8'));
const pin = read(new URL('./package.json', import.meta.url)).dependencies['@upstash/context7-mcp'];
if (!existsSync(pkg) || read(pkg).version !== pin) {
  execFileSync('npm', ['ci', '--ignore-scripts', '--no-audit', '--no-fund', '--cache', '.npm-cache'], {
    cwd: dir,
    shell: process.platform === 'win32',
    stdio: ['ignore', 2, 2],
  });
}
await import('./node_modules/@upstash/context7-mcp/dist/index.js');
