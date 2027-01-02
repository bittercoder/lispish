;; title: Shapes
;; description: Say what a dictionary holds, and name a type of your own.
;; topic: Types
;; icon: types.svg

(deftype Order {:id Integer :lines (List String)})
(deftype Meters :distinct Double) ; no other Double passes as one
(defn summary [(order :type Order)]
  (str "order " (:id order) ": " (count (:lines order)) " lines"))

(println (summary {:id 7 :lines (list "tea" "cake")}) (Meters 2.5))
(def (stock :type (MutableDictionary String Integer)) (mutable-dict))
(put! stock "tea" 3) ; check refuses a value that isn't an Integer
; A wrong item says where it is
; The call is wrong on purpose, and (expect Any ...) tells check not to report it
(try (summary (expect Any {:id 8 :lines (list "tea" 2)}))
  (catch System.Exception e (.Message e)))
