// Runs the published Lispish.Wasm under Node, as the page's worker will use it.
//   dotnet publish src/Lispish.Wasm -c Release
//   node tests/Lispish.Wasm.Smoke/smoke.mjs
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';

const root = resolve(import.meta.dirname, '../..');
const framework = process.env.LISPISH_FRAMEWORK ?? 'net11.0';
const published = process.argv[2] ?? `${root}/src/Lispish.Wasm/bin/Release/${framework}/publish/wwwroot`;
const { dotnet } = await import(pathToFileURL(`${published}/_framework/dotnet.js`));
const { getAssemblyExports, getConfig } = await dotnet.create();
const lispish = (await getAssemblyExports(getConfig().mainAssemblyName)).Lispish.Wasm.Exports;

async function collect(run, source) {
    const output = [];
    await run(source, (kind, text) => output.push([kind, text]));
    return output;
}
const once = source => collect((code, output) => lispish.RunAsync(code, 0, output), source);
const repl = source => collect(lispish.ReplRunAsync, source);
const sleep = ms => new Promise(done => setTimeout(done, ms));

const examples = `${root}/examples/playground`;

const tests = {
    async 'every example of the Playground runs, and only the one with a typo to fix ends in an error'() {
        const ended = [];
        for (const file of readdirSync(examples).filter(name => name.endsWith('.lsp')).sort()) {
            const output = await once(readFileSync(`${examples}/${file}`, 'utf8'));
            // The supervisor's example crashes a process on purpose.
            const errors = output.filter(([kind, text]) => kind === 'error' && !text.startsWith('Process #<pid'));
            if (errors.length) ended.push([file, errors.map(([, text]) => text.split('\n')[0])]);
        }
        assert.deepEqual(ended, [['140-errors.lsp', ['error: Unbound symbol']]]);
    },
    async 'the brackets that unfinished code is missing are given'() {
        assert.equal(lispish.Closers('(defn f [x] (+ x 1\n(g)', 19), '))');
        assert.equal(lispish.Closers('(a)', 3), '');
        assert.deepEqual(JSON.parse(lispish.ApplyParinfer('indent', '', '(a (b', 5, -1)), { text: '(a (b))', cursor: 5, success: true });
        assert.equal(lispish.ParinferIndent('(defn f', 7), '  ');
        assert.equal(lispish.Closers('(a "text', 7), null);
    },
    async 'an error that can be put right says how, with the whole source put right'() {
        const seen = [];
        await lispish.RunAsync('(def total 1)\n(+ totl 1)', 0, (kind, text, shape) => seen.push([kind, shape]));
        const [kind, shape] = seen.at(-1);
        assert.equal(kind, 'error');
        assert.deepEqual(JSON.parse(shape).fixes, [{ title: 'Did you mean total?', source: '(def total 1)\n(+ total 1)' }]);
    },
    async 'a union case in JSON has its fields and says which case it is, also with a large integer'() {
        const source = `(defunion opt (some-of (n :type Integer)) (none-of)) (defrecord held [(x :type opt)])
            (println (System.Text.Json.JsonSerializer:Serialize
              {:a (held (some-of 1)) :b (held (some-of 99999999999999999999))}))`;
        const [, text] = (await once(source)).find(([kind]) => kind === 'printed');
        assert.ok(text.includes('"a":{"X":{"$type":"some-of","N":1}}'), text);
        assert.ok(text.includes('"b":{"X":{"$type":"some-of","N":99999999999999999999}}'), text);
    },
    async 'a case passed straight to JSON says which it is, and what is worked out is written'() {
        const source = `(defunion size (big (n :type Integer)) (none))
            (defrecord held [(s :type size)] (:members (property Twice Int32 (get [this] 2))))
            (println (System.Text.Json.JsonSerializer:Serialize (big 1)))
            (println (System.Text.Json.JsonSerializer:Serialize (list (held (big 2)))))`;
        const output = await once(source);
        const printed = output.filter(([kind]) => kind === 'printed').map(([, text]) => text.trim());
        assert.deepEqual(printed, ['{"$type":"big","N":1}', '[{"S":{"$type":"big","N":2},"Twice":2}]'], JSON.stringify(output));
    },
    async 'code that never ends is stopped at the limit of steps, and what follows is run'() {
        const output = await collect((code, shown) => lispish.RunAsync(code, 100_000, shown),
            '(defn spin [n] (spin (+ n 1))) (spin 0)');
        assert.equal(output.at(-1)[0], 'error');
        assert.match(output.at(-1)[1], /^Stopped: this took more than 100000 steps/);
        assert.deepEqual(await once('(+ 1 2)'), [['value', '3']]);
    },

    async 'the types of System.Threading.Channels are found, as the page on channels and .NET uses them'() {
        assert.deepEqual(await once(`(def sink (System.Threading.Channels.Channel:CreateUnbounded<System.Int32>))
            (await (to-writer (to-chan '(1 2 3)) (.Writer sink)))
            (.Count (.Reader sink))`).then(o => o.at(-1)), ['value', '3']);
    },
    async 'a fresh run prints and returns values'() {
        assert.deepEqual(await once('(System.Console:WriteLine "hi") (+ 1 2)'),
            [['printed', 'hi\n'], ['value', 'nil'], ['value', '3']]);
        await once('(def x 1)');
        assert.equal((await once('x'))[0][0], 'error');
    },
    async 'a go block that fails with nothing looking at it is told of'() {
        const output = await repl('(go (first 5))');
        for (let i = 0; i < 200 && !output.some(([kind]) => kind === 'error'); i++) await sleep(50);
        assert.match(output.find(([kind]) => kind === 'error')?.[1] ?? '', /^A go block failed and nothing was waiting for it:/);
    },
    async 'rich output is given with its plain text, and its media type and bundle in place of the spans'() {
        const seen = [];
        await lispish.RunAsync('(update-display "g" (show-mermaid "graph TD; A-->B"))', 0,
            (kind, text, rich) => seen.push([kind, text, JSON.parse(rich)]));
        assert.deepEqual(seen, [['rich', 'graph TD; A-->B', {
            mediaType: 'text/vnd.mermaid', updateId: 'g',
            bundle: { 'text/plain': 'graph TD; A-->B', 'text/vnd.mermaid': 'graph TD; A-->B' },
        }]]);
        assert.equal(seen.length, 1);
        assert.deepEqual(await once('1'), [['value', '1']]);
    },
    async 'the REPL keeps what was defined until it is reset'() {
        await repl('(def y 41)');
        assert.deepEqual(await repl('(+ y 1)'), [['value', '42']]);
        await repl(`(System.IO.File:WriteAllText "shapes.lsp" "(module shapes (export)) (def secret 42)")`);
        await repl('(require "shapes.lsp") (in-module shapes)');
        assert.equal(lispish.ReplModuleName(), 'shapes');
        lispish.ReplReset();
        assert.equal(lispish.ReplModuleName(), null);
        assert.equal((await repl('y'))[0][0], 'error');
    },
    async 'incomplete input is known'() {
        assert.equal(lispish.IsIncomplete('(+ 1'), true);
        assert.equal(lispish.IsIncomplete('(+ 1)'), false);
    },
    async 'defclass works'() {
        const output = await once(`
            (defclass Greeter
              (property Name System.String)
              (constructor [this (name System.String)] (set! (.Name this) name))
              (method Greet [this] System.String (System.String:Concat "Hello " (.Name this))))
            (.Greet (new Greeter "Ada"))`);
        assert.deepEqual(output.at(-1), ['value', '"Hello Ada"']);
    },
    async 'the REPL can be reset after it has defined a class'() {
        await repl('(defclass Gone (property X System.Int32))');
        await repl('(new Gone)');
        lispish.ReplReset();
        assert.deepEqual(await repl('(defclass Gone (property Y System.Int32)) (.Y (new Gone))'), [
            ['value', 'Gone'], ['value', '0']]);
    },
    async 'processes run on the browser\'s one thread'() {
        const output = await once(`
            (def server (spawn (fn-async []
                                    (receive (list :ping from) (send from :pong)))))
            (def client (spawn (fn-async []
                                    (send server (list :ping (self)))
                                    (receive :pong (System.Console:WriteLine "pong")))))
            (await (wait-exit client))`);
        assert.ok(output.some(([kind, text]) => kind === 'printed' && text === 'pong\n'), JSON.stringify(output));
        assert.equal(output.some(([kind]) => kind === 'error'), false, JSON.stringify(output));
    },
    async 'servers and supervisors run in the browser'() {
        const output = await once(`
            (defserver counter
              (init [n] n)
              (call :get n (reply n n))
              (tell :bump n (noreply (+ n 1))))
            (defn-async worker [] (receive :never nil))
            (def me (spawn (fn-async []
                                (let [sup (spawn supervisor :one-for-one (list (child :c counter 5)))]
                                  (await (System.Threading.Tasks.Task:Delay 50))
                                  (let [c (second (first (await (call sup :which-children))))]
                                    (tell c :bump)
                                    (System.Console:WriteLine (str "n=" (await (call c :get))))
                                    (exit c :boom)
                                    (await (System.Threading.Tasks.Task:Delay 50))
                                    (let [c2 (second (first (await (call sup :which-children))))]
                                      (System.Console:WriteLine (str "again n=" (await (call c2 :get)))))
                                    (exit sup :shutdown))))))
            (await (wait-exit me))`);
        const printed = output.filter(([kind]) => kind === 'printed').map(([, text]) => text).join('');
        assert.equal(printed, 'n=6\nagain n=5\n', JSON.stringify(output));
        assert.equal(output.some(([kind]) => kind === 'error'), false, JSON.stringify(output));
    },
    async 'await on a delay resumes'() {
        const output = await once('(await (System.Threading.Tasks.Task:Delay 20)) (System.Console:WriteLine "after")');
        assert.ok(output.some(([kind, text]) => kind === 'printed' && text === 'after\n'), JSON.stringify(output));
    },
    async 'output of what is not awaited still arrives'() {
        const output = await once(`
            (defn-async later []
              (await (System.Threading.Tasks.Task:Delay 20))
              (System.Console:WriteLine "later"))
            (def task (later))`);
        await sleep(200);
        assert.ok(output.some(([, text]) => text === 'later\n'), JSON.stringify(output));
    },
    async 'recursion that is too deep says the stack is full'() {
        const [[kind, text]] = (await once(
            '(defn sum [n] (if (= n 0) 0 (+ n (sum (- n 1))))) (sum 100000)')).slice(-1);
        assert.equal(kind, 'error');
        assert.match(text, /The stack is full after \d+ nested calls/);
        assert.deepEqual(await once('(+ 1 1)'), [['value', '2']]);
    },
    async 'an error says how its parts are coloured'() {
        const sent = [];
        await lispish.RunAsync('(nope)', 0, (...output) => sent.push(output));
        const [, text, spans] = sent.at(-1);
        const [first] = JSON.parse(spans);
        assert.deepEqual([first.class, text.slice(first.start, first.start + first.length)], ['label', 'error']);
    },
    async 'common libraries are found'() {
        const output = await once('(.ToString (new System.Xml.Linq.XElement (System.Xml.Linq.XName:Get "a")))');
        assert.deepEqual(output, [['value', '"<a />"']]);
    },
    async 'data frames load and are drawn as a table'() {
        const output = [];
        await lispish.RunAsync('(require lispish.frames :as f) (f/from (list (new System.Version 1 2)))', 0,
            (kind, text, rich) => output.push([kind, text, rich]));
        const [kind, text, written] = output.at(-1);
        const rich = JSON.parse(written);
        assert.equal(kind, 'rich');
        assert.match(text, /1 row, 6 columns/);
        assert.equal(rich.mediaType, 'application/x-lispish-table');
        assert.equal(JSON.parse(rich.bundle[rich.mediaType]).columns[1], 'Minor');
    },
    async 'data frames are read and written, to text and to files kept in memory'() {
        const output = await once(`
            (require lispish.frames :as f)
            (def df (f/parse-html "<table><tr><th>a &amp; b<th>code<tr><td>1.5<td>007</table>"))
            (map (fn [name] (f/write df name) (f/to-csv (f/read name)))
                 ["x.csv" "x.tsv" "x.md" "x.html" "x.json"])
            (f/to-json (f/parse-markdown (f/to-markdown df)))`);
        assert.deepEqual(output.filter(([kind]) => kind === 'error'), []);
        assert.equal(output.at(-1)[1], JSON.stringify('[{"a & b":1.5,"code":"007"}]'));
        assert.match(output.at(-2)[1], /a & b,code\\n1\.5,007/);
    },
    async 'data frames are filtered, added to and sorted'() {
        const output = await once(`
            (require lispish.frames :as f)
            (-> (f/columns :fruit ["pear" "apple" "fig"] :units [3 12 0] :price [0.75M 0.50M 0.20M])
                (f/where (> :units 0))
                (f/with :label (str (.ToUpper :fruit) " " (* :units :price)))
                (f/sort-by :fruit)
                (f/column :label))`);
        assert.deepEqual(output.filter(([kind]) => kind === 'error'), []);
        assert.equal(output.at(-1)[1], '["APPLE 6.00" "PEAR 2.25"]');
    },
    async 'data frames are grouped, joined and reshaped'() {
        const output = await once(`
            (require lispish.frames :as f)
            (def sales (f/columns :fruit ["fig" "fig" "plum"] :quarter ["q1" "q2" "q2"] :sold [1.50M 2M 3M]))
            (def totals (f/agg (f/group-by sales :fruit) :sold (sum :sold) :mid (median :sold)))
            (f/to-json (f/join totals (f/pivot-wider sales :names-from :quarter :values-from :sold) :on :fruit))`);
        assert.deepEqual(output.filter(([kind]) => kind === 'error'), []);
        assert.match(output.at(-1)[1], /fig.*3\.50.*plum/);
    },
    async 'duckdb and arrow say they are not in the browser'() {
        const output = await once('(require lispish.duck :as duck) (duck/sql "select 1")');
        assert.equal(output.at(-1)[0], 'error');
        assert.match(output.at(-1)[1], /duck\/sql is not available in the browser/);
    },
    async '.NET exception messages are sentences, not resource keys'() {
        const [[kind, text]] = (await once('(.Substring "abc" 5)')).slice(-1);
        assert.equal(kind, 'error');
        assert.match(text, /startIndex cannot be larger than length of string/);
    },
    async 'a run is recorded step by step, with its flow and watches'() {
        const source = `(flow f (a (flow/source (list 1 2))) (b (flow/map inc) :in a) (c (flow/sink println) :in b))
            (await (flow/wait (flow/start f)))`;
        const recording = JSON.parse(await lispish.RecordAsync(source, '["(+ 1 1)"]'));
        assert.deepEqual(recording.output.filter(o => o.kind === 'error'), []);
        assert.deepEqual(recording.flow.map(node => node.id), ['a', 'b', 'c']);
        assert.ok(recording.steps.some(step => step.kind === 'node' && step.node === 'c' && step.item === '3'));
        assert.equal(recording.steps.at(-1).kind, 'end');
        assert.equal(recording.steps[0].watches[0].value, '2');
    },
    async 'code is formatted'() {
        assert.equal(lispish.Format('(when a b)', 6), '(when a\n  b)');
        assert.equal(lispish.Format('(when', 60), null);
    },
    async 'the repl completes what it has defined'() {
        await repl('(def smoke-completion-name 1)');
        assert.deepEqual(JSON.parse(lispish.Complete('(smoke-comp', 11, false)), { start: 1, items: ['smoke-completion-name'], details: ['value'], kinds: ['value'] });
    },
    async 'the repl completes what a docstring says'() {
        await repl('(defn smoke-documented [x] "Says it.\\nMore." x)');
        assert.deepEqual(JSON.parse(lispish.Complete('(smoke-doc', 10, false)), { start: 1, items: ['smoke-documented'], details: ['(smoke-documented x) - Says it.'], kinds: ['function'] });
        assert.match(JSON.parse(lispish.Complete('(filte', 6, false)).details[0], /^\(filter pred coll\) - /);
    },
    async 'everything is offered before a letter is typed, when asked'() {
        assert.equal(JSON.parse(lispish.Complete('(', 1, false)).items.length, 0);
        assert.ok(JSON.parse(lispish.Complete('(', 1, true)).items.includes('map'));
    },
    async 'source is highlighted'() {
        assert.deepEqual(JSON.parse(lispish.Highlight('(f "a") ; c'))[0], { start: 0, length: 1, class: 'bracket1' });
    },
};

let failed = 0;
for (const [name, test] of Object.entries(tests)) {
    try {
        await test();
        console.log(`ok   ${name}`);
    } catch (error) {
        failed++;
        console.log(`FAIL ${name}\n${error.message}`);
    }
}
process.exit(failed ? 1 : 0);
