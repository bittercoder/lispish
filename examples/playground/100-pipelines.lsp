;; title: Pipelines
;; description: Chain calls in the order they happen with -> and ->>.
;; topic: The language
;; icon: pipelines.svg

; Nested calls read from the inside out
(reduce + (map (fn [(x :type Integer)] (* x x)) (filter even? (range 10))))

; ->> passes each result on as the last argument
(->> (range 10)
     (filter even?)
     (map (fn [(x :type Integer)] (* x x)))
     (reduce +))

; -> passes it as the first
(-> "  lisp on .net  " (.Trim) (.ToUpper) (.Replace " " "-"))
