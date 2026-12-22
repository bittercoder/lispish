# Showing more than text

A value can be shown as something other than the text that prints it, such as a diagram. What it is shown as is a
*bundle*: a map from a media type, such as `text/vnd.mermaid` or `text/html`, to a string. The bundle always has
`text/plain`, the text that is shown where nothing can draw the other forms. The terminal REPL, for one, shows only
the plain text.

`show-mermaid` makes a value that is a [Mermaid](https://mermaid.js.org) diagram. Its plain text is the diagram's
source:

```lisp
(show-mermaid "graph TD; A-->B")
;=> graph TD; A-->B
```

`display` makes one of any media type; the data is its plain text too.

```lisp
(display "text/html" "<b>bold</b>")
;=> <b>bold</b>
```

## Values that can be displayed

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

## Replacing what was shown

`update-display` gives a displayable value an id. A host that is told of a display with an id that it has shown before
replaces the earlier one, as a live view needs to change.

```lisp
(update-display "graph" (show-mermaid "graph TD; A-->B"))
;=> graph TD; A-->B
```

## What draws it

Each thing a run shows reaches the host as an output of a kind: printed text, a value, an error, a request to clear,
or, for a displayable value, a rich output. A rich output has its plain text, its bundle, the media type that is best
drawn (the first that is not `text/plain`) and the id, if there is one. A host that does not know the media type shows
the plain text. Nothing in the browser draws Mermaid diagrams yet, so on this site they appear as their source.
