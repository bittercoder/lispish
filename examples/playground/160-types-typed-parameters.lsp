;; title: Typed parameters
;; description: Say what a function takes, and see the mistake where it is made.
;; topic: Types
;; icon: types.svg

(defn order [(item :type String)
             &key (count 1 :type (Integer :min 1))] :returns String
  (str count " x " item))

(println (order "tea" :count 2))
(println (type-of 2.5))

; A wrong value says which parameter it was for
; The call is wrong on purpose, and (expect Any ...) tells check not to report it
(try (order "coffee" :count (expect Any 0))
  (catch System.Exception e (.Message e)))
(println (:message (expect {:message String} (first (expect (Seq Any) (check (order 42))))))) ; without running
(println (:type (infer (order "tea"))) (count (expect (Seq Any) (unknowns))))
