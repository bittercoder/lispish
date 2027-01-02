# Errors as JSON

`lispish --errors=json` writes each error as a JSON object, for a program or an agent to read. Put the option before
the file:

```sh
lispish --errors=json main.lsp
```

For a `main.lsp` with a misspelt name, one line goes to standard error. It's laid out over several here:

```json
{"severity":"error","source":"script","title":"Unbound symbol","message":"Unbound symbol: totl",
 "labels":[{"primary":true,"file":"/code/main.lsp","line":2,"column":4,"endLine":2,"endColumn":8,
            "text":"nothing is named totl"}],
 "explanation":null,"expectedIntro":null,"expected":null,"actualIntro":null,"actual":null,
 "hint":"Did you mean total?",
 "fixes":[{"title":"Did you mean total?","confidence":"likely",
           "edits":[{"file":"/code/main.lsp","line":2,"column":4,"endLine":2,"endColumn":8,"newText":"total"}]}],
 "calls":[]}
```

`lispish --errors=json check` writes what the check finds the same way, a line for each error or warning. The summary,
such as `Checked 2 files: 1 error.`, still goes to standard output.

The exit code is the same as without the option. Your program's own output still goes to standard output. Anything it
writes to standard error itself isn't changed.

## The object

| Key | Holds |
| --- | --- |
| `severity` | `"error"` or `"warning"` |
| `source` | `"script"`, `"check"`, `"process"`, `"flow"`, `"task"`, `"async"` or `"callback"`. See below |
| `process` | the crashed process, such as `"#<pid 1>"`. Only for `"process"` |
| `flow`, `node` | the names of the flow and the node that failed. Only for `"flow"` |
| `task` | `"go"`, `"ch/each"` or `"ch/sink"`. Only for `"task"` |
| `title` | the kind of problem |
| `message` | one sentence, as `.Detail` has it |
| `labels` | the places in the source. The one with `primary` is where the error is |
| `explanation` | why, or `null` |
| `expected`, `actual` | what was needed and what was given, each introduced by `expectedIntro` and `actualIntro` |
| `hint` | what to do, or `null` |
| `fixes` | edits that would put it right |
| `calls` | the functions that were waiting, innermost first, with `function`, `file`, `line`, `column` and `times` |

The `source` says what reported the error:

| Source | Reports |
| --- | --- |
| `"script"` | an error that stopped your script |
| `"check"` | what `lispish check` found |
| `"process"` | a [crashed process](process-failure.md) |
| `"flow"` | a [flow that failed](flows-running.md#when-a-node-fails) with nothing waiting for it |
| `"task"` | a [`go`, `ch/each` or `ch/sink` task](async.md#errors-nothing-looks-at) that failed with nothing looking at it |
| `"async"` | an error in an async function that nothing was waiting for |
| `"callback"` | an error in a function that .NET called on a thread of its own, such as a timer's |

A call with a `null` function stands for `times` calls that were left out of a long list.

## Places and fixes

Lines and columns count from 1. Columns are UTF-16 characters. `endColumn` is just past the last character, so an
edit that inserts text ends where it starts. `file` is a full path.

A fix has a `title`, a `confidence` and its `edits`. Make all the edits of one fix together, working from the end of
the file back.

| Confidence | Means |
| --- | --- |
| `certain` | only one thing could have been meant |
| `likely` | one good guess |
| `suggestion` | one of several, or it has a part such as `<value>` for you to fill in |

A program that hosts Lispish can [read the same data](embedding-errors.md#your-own-errors) from the exception.
