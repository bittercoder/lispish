// Serves the built site on this machine only, under /lispish/ as GitHub Pages does.
//   node scripts/serve.mjs [--port <port>] [--open [page]]
// The port is 8080 unless --port or the PORT variable says otherwise.
import { spawn } from 'node:child_process';
import { existsSync } from 'node:fs';
import { readFile, realpath, stat } from 'node:fs/promises';
import { createServer } from 'node:http';
import { extname, join, resolve, sep } from 'node:path';
import { parseArgs } from 'node:util';

const prefix = '/lispish/';
const types = {
    '.html': 'text/html; charset=utf-8',
    '.css': 'text/css; charset=utf-8',
    '.js': 'text/javascript; charset=utf-8',
    '.mjs': 'text/javascript; charset=utf-8',
    '.json': 'application/json; charset=utf-8',
    '.svg': 'image/svg+xml',
    '.wasm': 'application/wasm',
};

const { values, positionals } = parseArgs({
    options: { port: { type: 'string' }, open: { type: 'boolean' } },
    allowPositionals: true,
});
const port = Number(values.port ?? process.env.PORT ?? 8080);

const folder = resolve(import.meta.dirname, '../artifacts/site');
if (!existsSync(folder)) {
    console.error('There is no site to serve. Build it first with: pnpm site:build');
    process.exit(1);
}

// The file that an address names, or null if there is none inside the site.
async function find(path) {
    if (!path.startsWith(prefix)) return null;
    try {
        const root = await realpath(folder);
        let file = await realpath(join(root, decodeURIComponent(path.slice(prefix.length))));
        if ((await stat(file)).isDirectory()) file = await realpath(join(file, 'index.html'));
        return file.startsWith(root + sep) ? file : null;
    } catch {
        return null;
    }
}

const server = createServer(async (request, response) => {
    const path = request.url.split('?')[0];
    if (path === '/' || path === prefix.slice(0, -1)) {
        response.writeHead(302, { Location: prefix }).end();
        return;
    }

    const file = await find(path);
    const body = file && await readFile(file).catch(() => null);
    if (!body) {
        response.writeHead(404, { 'Content-Type': 'text/plain' }).end('Not found\n');
        return;
    }

    response.writeHead(200, {
        'Content-Type': types[extname(file)] ?? 'application/octet-stream',
        'Content-Length': body.length,
        'Cache-Control': 'no-store',
    }).end(body);
});

// Tries each command in turn until one succeeds.
function run([first, ...rest]) {
    if (!first) {
        console.error('No browser could be opened; open the address yourself.');
        return;
    }
    const [command, ...args] = first;
    let failed = false;
    const next = () => { if (!failed) { failed = true; run(rest); } };
    spawn(command, args, { stdio: 'ignore' })
        .on('error', next)
        .on('exit', code => { if (code !== 0) next(); });
}

function open(url) {
    if (process.platform === 'darwin') run([['open', '-a', 'Google Chrome', url], ['open', url]]);
    else if (process.platform === 'win32') run([['cmd', '/c', 'start', '', 'chrome', url], ['cmd', '/c', 'start', '', url]]);
    else run(['google-chrome', 'google-chrome-stable', 'chromium', 'chromium-browser', 'xdg-open'].map(name => [name, url]));
}

server.on('error', error => {
    console.error(error.code === 'EADDRINUSE'
        ? `Port ${port} is in use. Choose another with --port <port> or PORT=<port>.`
        : error.message);
    process.exit(1);
});

server.listen(port, '127.0.0.1', () => {
    const url = `http://127.0.0.1:${server.address().port}${prefix}`;
    console.log(`Serving the site at ${url}. Press Ctrl+C to stop.`);
    if (values.open) open(url + (positionals[0] ?? ''));
});
