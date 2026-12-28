// Runs one share of the test classes of Lispish.Tests, so that CI can run the shares side by side. Every class is in
// exactly one share, new ones too. Build the project first.
//   node scripts/test-shard.mjs <share> <shares>
import { execFileSync, spawnSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';

export const share = (classes, index, count) => [...classes].sort().filter((_, i) => i % count === index - 1);

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
    const [index, count] = process.argv.slice(2).map(Number);
    if (!(Number.isInteger(index) && Number.isInteger(count) && index >= 1 && index <= count)) {
        console.error('Usage: node scripts/test-shard.mjs <share> <shares>, such as 1 3 for the first of three.');
        process.exit(2);
    }

    const run = ['run', '--no-build', '--project', 'tests/Lispish.Tests', '--'];
    const listed = execFileSync('dotnet', [...run, '-noLogo', '-list', 'classes'], { encoding: 'utf8' });
    const classes = listed.split(/\r?\n/).filter(line => /^Lispish(\.[\w+]+)+$/.test(line));
    if (classes.length === 0) {
        console.error(`No test classes were listed, only:\n${listed}`);
        process.exit(1);
    }

    const mine = share(classes, index, count);
    console.log(`Share ${index} of ${count}: ${mine.length} of ${classes.length} test classes.`);
    const tests = spawnSync('dotnet', [...run, ...mine.flatMap(name => ['-class', name])], { stdio: 'inherit' });
    process.exit(tests.status ?? 1);
}
