// Test MCP discovery locally. No prompts, code or account credentials are sent to the documentation service.
import { spawn } from 'node:child_process';
import { createInterface } from 'node:readline';
import assert from 'node:assert/strict';
import { fileURLToPath } from 'node:url';
const entry = fileURLToPath(new URL('./start.mjs', import.meta.url));
const child = spawn(process.execPath, [entry], { stdio: ['pipe', 'pipe', 'inherit'] });
const lines = createInterface({ input: child.stdout });
const send = msg => child.stdin.write(JSON.stringify({ jsonrpc: '2.0', ...msg }) + '\n');
const timer = setTimeout(() => child.kill(), 20000);
try {
  send({ id: 1, method: 'initialize', params: { protocolVersion: '2025-06-18', capabilities: {}, clientInfo: { name: 'riseup-check', version: '1' } } });
  const tools = [];
  for await (const line of lines) {
    const response = JSON.parse(line);
    assert.ok(!response.error, response.error?.message);
    if (response.id === 1) {
      send({ method: 'notifications/initialized' });
      send({ id: 2, method: 'tools/list', params: {} });
    }
    if (response.id === 2) {
      tools.push(...response.result.tools.map(tool => tool.name));
      break;
    }
  }
  assert.ok(tools.includes('resolve-library-id') && tools.includes('query-docs'));
  console.log('Context7 tools', tools);
} finally {
  clearTimeout(timer);
  child.kill();
}
