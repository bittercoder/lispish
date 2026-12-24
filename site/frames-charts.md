# Charts from frames

`f/bar`, `f/line`, `f/scatter` and `f/histogram` draw a [frame](data-frames.md) as a chart. Each one returns a
[displayable](displayables.md) SVG picture. You name the columns to plot with `:x` and `:y`.

```lisp
(require lispish.frames :as f)
(define stock (f/columns :fruit #("apple" "pear" "fig") :units #(30 12 5)))

(f/bar stock :x :fruit :y :units :title "Fruit in stock")
```

Hover over a bar or a point to read its values. A chart follows the page's light or dark theme, and `:theme :dark` or
`:theme :light` fixes it. `:width` and `:height` set its size in pixels.

A bar chart needs one row for each bar, so total the rows first with [`f/agg`](frames-grouping.md). Bars lie on their
sides when the names don't fit under them.

## Lines and points

`:series` names a column whose values each get their own colour. A line runs through `:x` in order when it holds
numbers or dates. Names stay in the order of the rows.

```lisp
(require lispish.frames :as f)
(define days (map (=> d (new System.DateOnly 2026 3 d)) (range 1 8)))
(define sales (f/columns :day (concat days days)
                         :total #(12 15 14 19 22 30 28   8 9 13 12 17 21 25)
                         :shop #("north" "north" "north" "north" "north" "north" "north"
                                 "south" "south" "south" "south" "south" "south" "south")))

(f/line sales :x :day :y :total :series :shop :height 280)
```

A scatter chart draws a point for each row. `:x` holds numbers or dates. Each series also has its own shape.

```lisp
(require lispish.frames :as f)
(define pets (f/columns :weight #(4.1 3.8 5.2 30.5 22.0 12.4 1.1 0.9)
                        :height #(25 23 28 61 55 40 15 14)
                        :kind #("cat" "cat" "cat" "dog" "dog" "dog" "ferret" "ferret")))

(f/scatter pets :x :weight :y :height :series :kind)
```

## Histograms

A histogram shows how the numbers in one column are spread. It counts how many fall in each of a row of equal ranges,
called *bins*. Name the column after the frame.

```lisp
(require lispish.frames :as f)
(define prices (f/columns :price (map (=> n (+ (rem (* n 37) 101) (rem (* n 17) 53))) (range 0 200))))

(f/histogram prices :price)
```

The bins get a round width. `:bins 20` asks for exactly 20 bins from the smallest value to the largest, and
you can ask for up to 200. A value on the
edge between two bins counts in the upper one, and the largest value counts in the last.

## A chart that keeps up

Give a chart an id with [`update-display`](displayable-protocol.md#showing-a-value-while-a-program-runs), and each one
you show replaces the last. This redraws the totals as [batches of rows](frames-channels.md#batches) arrive.

```lisp
(require lispish.frames :as f)
(define orders (to-chan (list {:fruit "apple" :units 3} {:fruit "pear" :units 1}
                              {:fruit "apple" :units 2} {:fruit "fig" :units 5})))
(define (totals frame) (f/agg (f/group-by frame :fruit) :units (sum :units)))

(define seen (atom (f/columns)))
(doseq-chan (batch (f/batch 2 orders))
  (let (now (swap! seen (=> so-far (totals (f/append so-far batch)))))
    (display! (update-display "totals" (f/bar now :x :fruit :y :units :height 260)))))
```

## Data and limits

Every function also takes a [lazy plan](frames-lazy.md), and runs it. Rows with a missing `x` or `y` are left out,
except that a missing `y` leaves a gap in a line.

A chart has at most 8 series, a bar chart 100 bars, and a chart 5,000 points. A histogram counts any number of rows. A
line chart with more than 1,000 points has nothing to hover over.

## In a terminal

A [terminal that draws pictures](displayables-terminal.md) shows the chart. Elsewhere you see its data as a table of up
to 20 rows. A script shows a chart when you call `display!`.

To get the SVG text, for a file of your own, take it from the chart's bundle:

```lisp
(require lispish.frames :as f)
(define chart (f/bar (f/columns :fruit #("fig") :units #(5)) :x :fruit :y :units))

(.Substring (get (display-bundle chart) "image/svg+xml") 0 4)
;=> "<svg"
```
