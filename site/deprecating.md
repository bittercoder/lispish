# Deprecating a name

`deprecate` marks a definition that you want its callers to stop using. It keeps working and warns them.

```lisp
(defn surface [(side :type Number)] (* side side))
(defn area [(side :type Number)] (surface side))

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

Only a function, a macro or a generic function can be deprecated, as using one is what warns. A value such as a number
is an error. To deprecate a value, give it by a function. Only the deprecated name of a function or a macro warns, so
`(def surface area)` can be followed by deprecating `area`.

In a [module](modules.md), put `deprecate` in the module's file and keep exporting the name. Those who require it are
warned. You can't deprecate a special form such as `if`.

Lispish's own names are deprecated in the same way. [Upgrading](upgrading.md#how-long-a-deprecated-name-lasts) says how
long they last.
