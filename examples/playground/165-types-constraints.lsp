;; title: Constraints
;; topic: Types
;; description: Give a limit on a value a name and an error of its own.
;; icon: types.svg

(defconstraint multiple-of "The number has to divide by n."
  :on Integer [(n :type Integer)]
  :check (fn [value n] (= 0 (mod value n)))
  :error (fn [value n] (str "has to be a multiple of " n)))

(defn boxes [(eggs :type (Integer :multiple-of 6))] (/ eggs 6))
(println (boxes 12))
; The call is wrong on purpose, and (expect Any ...) tells check not to report it
(try (boxes (expect Any 8))
  (catch System.Exception e (println (.Message e))))
(defclass Vehicle)
(defclass Car (:extends Vehicle))
(println (matches? (Vehicle :derived) (new Car)))
