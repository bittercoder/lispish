;; title: Pattern matching
;; description: Take unions and lists apart with match.
;; topic: The language
;; icon: matching.svg

(defunion shape (circle radius) (rect width height)
  (:members (method Kind [this] string "a shape")))

(defn describe [s]
  (match s
    (circle r) :when (> r 5) "a big circle"
    (circle _) "a circle"
    (rect w h) :when (= w h) "a square"
    (rect _ _) "a rectangle"))

(map describe (list (circle 9) (rect 3 3) (rect 2 5)))
(.Kind (circle 1))
(match '(1 2 3 4)
  (list x y & more) (str x " and " y ", then " (count (expect (Seq Integer) more)) " more")
  :else "something else")
