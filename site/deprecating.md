# Deprecating a name

`deprecate` marks a definition that you want its callers to stop using. It keeps working and warns them.

```lisp
(define (surface side) (* side side))
(define (area side) (surface side))

(deprecate area :since "1.4" :use surface)

(area 3)
;=> 9
```

Write it after the definition. `:since` is the version that deprecated the name, written as a string. It's your
library's version. `:use` is the replacement: a name, or a string such as `"the :fast option"`. It can be left out.

## Who is warned

| Where | What happens |
| --- | --- |
| Running the program | One warning on standard error, the first time the name is called |
| [`lispish check`](testing.md#checking) | A warning at each use |
| Your editor | The same warning, with a quick fix when `:use` is a name |

```text
Warning: 'area' is deprecated since 1.4: use surface instead (used at app.lsp:6:1)
```

A function, macro or generic function warns when it runs. A value made with `define`, such as a number, is only
reported by `check` and your editor.

In a [module](modules.md), put `deprecate` in the module's file and keep exporting the name. Those who require it are
warned. You can't deprecate a special form such as `if`.

Lispish's own names are deprecated in the same way. [Upgrading](upgrading.md#how-long-a-deprecated-name-lasts) says how
long they last.
