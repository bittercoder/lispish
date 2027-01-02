;; title: Both of two types
;; description: Ask for a value that is two things at once.
;; topic: Types
;; icon: types.svg

(deftype Named {:name String})
(deftype Priced {:price Decimal})

(defn label [(item :type (and Named Priced))]
  (str (:name item) " costs " (:price item)))

(println (label {:name "tea" :price 3M}))
; The call is wrong on purpose, and (expect Any ...) tells check not to report it
(try (label (expect Any {:name "tea"}))
  (catch System.Exception e (.Message e)))
