# The Displayable protocol

The `Displayable` protocol lets a type of your own be shown as [more than text](displayables.md). Extend the type with
a `display-bundle` method that returns a map from media types to strings:

```lisp
(defrecord point (x y))

(extend point Displayable
  (display-bundle (p)
    {"text/plain" (str "(" (point-x p) ", " (point-y p) ")")
     "text/html" (str "<b>" (point-x p) "</b>, <b>" (point-y p) "</b>")}))

(point 1 2)
;=> (1, 2)
;as text/html> <b>1</b>, <b>2</b>
(satisfies? Displayable (point 1 2))
;=> true
```

## The rules for a bundle

Every media type and its data must be a string, and `text/plain` is required. The data of a picture is its bytes in
[base64](images.md). A bundle that breaks a rule throws when the value is shown:

```lisp
(defrecord bare ())

(extend bare Displayable
  (display-bundle (b) {"text/html" "<i>bare</i>"}))

(bare)
;error> display-bundle must give a map with text/plain as a string
```

When a bundle has several forms, [the host picks one](media-types.md#which-form-is-drawn).

## Plain data

Maps and lists have no type of their own to extend. For these, pass `register-display!` a test and a function that
returns the bundle.

```lisp
(register-display! (lambda (x) (and (hash-map? x) (get x :celsius)))
                   (lambda (x)
                     {"text/plain" (str (get x :celsius) " C")
                      "text/html" (str "<b>" (get x :celsius) "</b> &deg;C")}))

{:celsius 21}
;=> 21 C
;as text/html> <b>21</b> &deg;C
```

The test runs on every value that's shown, so keep it quick and don't let it throw. Registered tests are tried before
the protocol, in the order you registered them. Registering the same bundle function again replaces its earlier test.

## Showing a value while a program runs

The REPL and browser pages show the result of what you evaluate. `display!` shows a value at any point. A script run with
`lispish file.lsp` doesn't show results, so call `display!` there. It prints the plain text.

`update-display` takes an id and a displayable value. A host that already shows something with that id replaces it.

```lisp
(display! (update-display "graph" (show-mermaid "graph TD; A-->B")))
(display! (update-display "graph" (show-mermaid "graph TD; A-->B-->C")))
;mermaid> graph TD; A-->B-->C
```

Only the value itself is shown this way. A displayable inside a list, or passed to `println`, prints as an ordinary
value.

A C# program that [embeds Lispish](embedding.md) calls `Evaluator.DisplayOf` to get the bundle of a value. It sets
`Evaluator.DisplaySink` to receive what `display!` shows.
