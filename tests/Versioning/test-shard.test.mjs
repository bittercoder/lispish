import assert from "node:assert/strict";
import { test } from "node:test";
import { share } from "../../scripts/test-shard.mjs";

test("every test class is in exactly one share", () => {
    const classes = ["E", "B", "A", "D", "C"];
    const shares = [1, 2, 3].map(index => share(classes, index, 3));

    assert.deepEqual(shares, [["A", "D"], ["B", "E"], ["C"]]);
});
