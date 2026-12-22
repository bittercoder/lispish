# The Displayable protocol

A value is shown as more than text if it is *displayable*. That is true of a value of a type that has a method of
`display-bundle`, and of a value that a hook has been registered for. A host that is given a displayable value asks for
its bundle, and draws the best form of it that it can. [Showing more than text](displayables.md) is the overview.

## A type that is displayable

A type is displayable if it has a method for `display-bundle` of the `Displayable` protocol, which gives the bundle.
It must have `text/plain`, and every media type and what it holds must be a string.

```lisp
(defrecord point (x y))

(extend point Displayable
  (display-bundle (p)
    {"text/plain" (str "(" (point-x p) ", " (point-y p) ")")
     "text/html" (str "<b>" (point-x p) "</b>, <b>" (point-y p) "</b>")}))

(point 1 2)
;=> (1, 2)
(satisfies? Displayable (point 1 2))
;=> true
```

A bundle that lacks `text/plain` is an error when the value is shown:

```lisp
(defrecord bare ())

(extend bare Displayable
  (display-bundle (b) {"text/html" "<i>bare</i>"}))

(bare)
;error> display-bundle must give a map with text/plain as a string
```

## The rules for a bundle

`display-bundle` gives a map. Its keys are media types and its values are what the type is shown as, and:

- it must have `text/plain`, the text for a host that can draw none of the others;
- every media type, and what it holds, must be a string. The data of a picture is its bytes in base64, as
  [images](images.md) says;
- the forms other than the plain text are offered to a host in the order of their names, but with the images last. A
  picture is a drawing of what the others describe, so a host that can draw the description (a page, which draws Mermaid)
  takes that, and one that can only show pictures (a terminal) takes those.

## Values that are plain data

A map or a list has no type of its own to extend, so `register-display!` takes a test and a function for the bundle. The
flow graphs of [drawing a flow](flow-render.md) are shown this way.

```lisp
(register-display! (lambda (x) (and (hash-map? x) (get x :celsius)))
                   (lambda (x)
                     {"text/plain" (str (get x :celsius) " C")
                      "text/html" (str "<b>" (get x :celsius) "</b> &deg;C")}))

{:celsius 21}
;=> 21 C
;as text/html> <b>21</b> &deg;C
```

The test is asked about every value that is shown, so it must be quick and must not throw. Registering the same bundle
function again replaces its test.

## Replacing what was shown

`update-display` gives a displayable value an id. A host that is told of a display with an id that it has shown before
replaces the earlier one, as a live view needs to change.

```lisp
(update-display "graph" (show-mermaid "graph TD; A-->B"))
;=> graph TD; A-->B
```

`display!` shows a value while a program runs, as a value returned at its end is shown. A host that wants these sets
`Evaluator.DisplaySink`, and a program that watches a flow uses it to draw each snapshot in the place of the last.
