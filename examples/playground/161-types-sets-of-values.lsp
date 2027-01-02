;; title: Sets of values
;; description: List what a parameter takes, and get told which one you meant.
;; topic: Types
;; icon: types.svg

(defenum Colour :red (:green "go"))

(defn paint [(colour :type Colour) (finish :type (one-of :matt :gloss))]
  (str colour " " finish))

(println (paint :green :matt))
(println (values-of Colour))
; The call is wrong on purpose, and (expect Any ...) tells check not to report it
(try (paint (expect Any :gren) :matt)
  (catch System.Exception e (.Message e)))
