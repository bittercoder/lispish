import assert from "node:assert/strict";
import { test } from "node:test";
import fs from "node:fs";

const read = (name) => JSON.parse(fs.readFileSync(new URL(name, import.meta.url)));
const grammar = read("../syntaxes/lispish.tmLanguage.json");
const configuration = read("../language-configuration.json");
const manifest = read("../package.json");

// Enough of how TextMate applies a grammar: line by line, the earliest match of the rules in force wins, and a
// begin rule brings its own rules until its end.
function scopes(text) {
  const flatten = (patterns) => patterns.flatMap((p) => {
    if (!p.include) return [p];
    const rule = grammar.repository[p.include.slice(1)];
    return rule.match || rule.begin ? [rule] : flatten(rule.patterns);
  });
  const found = [];
  const stack = [{ patterns: grammar.patterns }];
  for (const line of text.split("\n")) {
    let at = 0;
    while (at <= line.length) {
      const top = stack.at(-1);
      let best = null;
      const consider = (source, rule, isEnd) => {
        const regex = new RegExp(source, "gd");
        regex.lastIndex = at;
        const match = regex.exec(line);
        if (match && (!best || match.index < best.match.index)) best = { match, rule, isEnd };
      };
      if (top.end) consider(top.end, top, true);
      for (const rule of flatten(top.patterns ?? [])) consider(rule.match ?? rule.begin, rule, false);
      if (!best) break;
      const { match, rule, isEnd } = best;
      const take = (name, [from, to]) => name && found.push([line.slice(from, to), name.replace(/\.lispish$/, "")]);
      if (rule.match) {
        take(rule.name, match.indices[0]);
        for (const [group, capture] of Object.entries(rule.captures ?? {})) if (match.indices[group]) take(capture.name, match.indices[group]);
      }
      else if (!isEnd) for (const [group, capture] of Object.entries(rule.beginCaptures ?? {})) if (match.indices[group]) take(capture.name, match.indices[group]);
      if (isEnd) stack.pop();
      else if (rule.begin) stack.push(rule);
      at = match.index + match[0].length + (match[0].length === 0 && !rule.begin ? 1 : 0);
    }
  }
  return found;
}

const of = (text, scope) => scopes(text).filter(([, name]) => name.startsWith(scope)).map(([part]) => part);

test("def, defn and fn are keywords, and what they define is named", () => {
  assert.deepEqual(of("(defn area [r] (* r r)) (def x 1) (defn-async go! [] 1) (define (f) 1)", "entity.name"), ["area", "x", "go!", "f"]);
  assert.deepEqual(of("(defn a [] (fn [x] x)) (fn-async [] 1)", "keyword.control"), ["defn", "fn", "fn-async"]);
});

test("characters may be written with a backslash, even of a bracket or quote", () => {
  assert.deepEqual(of('[\\a \\( \\] \\" \\space \\u03BB #\\b] a\\b', "constant.character"), ["\\a", "\\(", "\\]", '\\"', "\\space", "\\u03BB", "#\\b"]);
});

test("~ ~@ and @ are prefixes at the start of a token only", () => {
  assert.deepEqual(of("`(a ~b ~@c @d e~f g@h)", "keyword.operator"), ["`", "~", "~@", "@"]);
});

test("a comma is whitespace, so is not an operator", () => {
  assert.deepEqual(of("[a, b,] {:a 1, :b ~c} #(f %, %2)", "keyword.operator"), ["~"]);
  assert.deepEqual(of("{:a 1, :b true}", "constant.other.keyword"), [":a", ":b"]);
});

test("a name ends at a bracket or brace", () => {
  assert.deepEqual(of("[true false]{:a nil}[12]", "constant.language"), ["true", "false", "nil"]);
  assert.deepEqual(of("{:a 12}", "constant.other.keyword"), [":a"]);
  assert.deepEqual(of("[12]{3}", "constant.numeric"), ["12", "3"]);
});

test("the editor knows every kind of bracket", () => {
  const pairs = [["(", ")"], ["[", "]"], ["{", "}"]];
  assert.deepEqual(configuration.brackets, pairs);
  for (const [open, close] of pairs) {
    assert.ok(configuration.autoClosingPairs.some((p) => p.open === open && p.close === close), open);
    assert.ok(configuration.surroundingPairs.some((p) => p[0] === open && p[1] === close), open);
  }
  const word = new RegExp(configuration.wordPattern, "g");
  assert.deepEqual("(f [total] {:a @state ~x})".match(word), ["f", "total", ":a", "state", "x"]);
  assert.deepEqual(manifest.contributes.grammars[0].unbalancedBracketScopes, ["constant.character.lispish"]);
});

test("the types of parameters are coloured as types, closed or half written", () => {
  for (const text of ["(defn f [(x :type String) (y :type (or (List Integer) nil))] x)", "(defn f [(x :type String) (y :type (or (List Integer"]) {
    assert.deepEqual(of(text, "support.type"), text.includes("nil") ? ["String", "List", "Integer"] : ["String", "List", "Integer"]);
    assert.ok(of(text, "keyword.operator.type").includes("or"));
  }
});

test("the values of a set and the test of a where are not types, and defenum names one", () => {
  assert.deepEqual(of("(defn f [(x :type (one-of :a :b)) (n :type (where Integer even? \"even\"))] x)", "support.type"), ["Integer"]);
  assert.deepEqual(of("(defenum Colour :red)", "entity.name"), ["Colour"]);
});

test("a :type that is a key or a value colours nothing as a type", () => {
  assert.deepEqual(of("(:type person) (assoc m :type (get x y))", "support.type"), []);
});
