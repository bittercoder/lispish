import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { createServer } from 'node:net';
import { resolve } from 'node:path';

const root = resolve(import.meta.dirname, '../..');

async function freePort() {
    const server = createServer().listen(0, '127.0.0.1');
    await once(server, 'listening');
    const { port } = server.address();
    server.close();
    return port;
}

/** Serves the built site on a free port, until its process is killed. The address is that of the site's folder. */
export async function serveSite() {
    const port = await freePort();
    const server = spawn(process.execPath, [`${root}/scripts/serve.mjs`, '--port', String(port)], { stdio: ['ignore', 'pipe', 'inherit'] });
    await once(server.stdout, 'data');
    return { server, site: `http://localhost:${port}/lispish/` };
}
