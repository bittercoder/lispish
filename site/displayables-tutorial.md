# Tutorial: writing your own displayable

This page makes a type that shows itself well wherever it is shown: a record of scores that is a table on a page, a bar
chart where pictures can be drawn, and plain text anywhere else. Every example runs by itself, and the checks on this
page run them.

The pages that this one draws on are [the Displayable protocol](displayable-protocol.md), [show forms](show-forms.md)
and [media types](media-types.md).

## 1. A record

A `scores` record holds the name of a team and its points by round.

```lisp
(defrecord scores (team points))

(scores "red" #(3 5 2))
;=> #<scores :team "red" :points #(3 5 2)>
```

## 2. Plain text

Plain text is what every host can show, so it comes first. `display-bundle` is a method of the `Displayable` protocol, and
it gives the bundle as a map. `text/plain` is the only entry that is required:

```lisp
(defrecord scores (team points))

(extend scores Displayable
  (display-bundle (s)
    {"text/plain" (str (scores-team s) ": " (join ", " (scores-points s)))}))

(scores "red" #(3 5 2))
;=> red: 3, 5, 2
```

## 3. A table

A page draws `application/x-lispish-table` as a table. The data is JSON of columns and rows, which `show-table` writes,
so a bundle can take its entry from one:

```lisp
(defrecord scores (team points))

(define (round-rows s)
  (map (lambda (i p) (vector (inc i) p)) (range 0 100) (scores-points s)))

(extend scores Displayable
  (display-bundle (s)
    (let (table (displayed-bundle (show-table #("round" "points") (round-rows s))))
      {"text/plain" (str (scores-team s) ": " (join ", " (scores-points s)))
       "application/x-lispish-table" (get table "application/x-lispish-table")})))

(scores "red" #(3 5 2))
;=> red: 3, 5, 2
;as application/x-lispish-table> {"columns":["round","points"],"rows":[[1,3],[2,5],[3,2]]}
```

## 4. A chart

The chart is an SVG document of a rectangle for each score. It is shown as a picture on a page, and in a terminal that
draws images, and is not what a host that does not sees:

```lisp
(defrecord scores (team points))

(define (bar i p)
  (str "<rect x='" (* i 12) "' y='" (- 50 (* p 8)) "' width='10' height='" (* p 8) "' fill='#36c'/>"))

(define (chart s)
  (str "<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 " (* 12 (count (scores-points s))) " 50'>"
       (join (map bar (range 0 100) (scores-points s)))
       "</svg>"))

(extend scores Displayable
  (display-bundle (s)
    {"text/plain" (str (scores-team s) ": " (join ", " (scores-points s)))
     "image/svg+xml" (chart s)}))

(scores "red" #(3 5 2))
;=> red: 3, 5, 2
;as image/svg+xml> <svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 36 50'><rect x='0' y='26' width='10' height='24' fill='#36c'/><rect x='12' y='10' width='10' height='40' fill='#36c'/><rect x='24' y='34' width='10' height='16' fill='#36c'/></svg>
```

## 5. HTML

HTML is the form with the most control, and the one that is cleaned before it is drawn, so write what you mean and no
more. Text from outside is not trusted: escape it with `html-escape` where it is put in markup.

```lisp
(defrecord scores (team points))

(define (esc s) (.Replace (.Replace (.Replace (str s) "&" "&amp;") "<" "&lt;") ">" "&gt;"))

(extend scores Displayable
  (display-bundle (s)
    {"text/plain" (str (scores-team s) ": " (join ", " (scores-points s)))
     "text/html" (str "<p><b>" (esc (scores-team s)) "</b>: " (esc (join ", " (scores-points s))) "</p>")}))

(scores "<red>" #(3 5 2))
;=> <red>: 3, 5, 2
;as text/html> <p><b>&lt;red&gt;</b>: 3, 5, 2</p>
```

## 6. Showing it while a program runs

`display!` shows a value now, rather than at the end of a program. A value shown with `update-display` and an id replaces
the earlier one with that id, which is how a changing value is shown in one place:

```lisp
(defrecord scores (team points))

(extend scores Displayable
  (display-bundle (s) {"text/plain" (str (scores-team s) ": " (join ", " (scores-points s)))}))

(display! (update-display "live" (scores "red" #(3))))
(display! (update-display "live" (scores "red" #(3 5))))
```

## Where next

[Media types](media-types.md) says which of these a host draws, [in the browser](displayables-browser.md) what is removed
from HTML, and [images](images.md) how to show a picture that a program made.
