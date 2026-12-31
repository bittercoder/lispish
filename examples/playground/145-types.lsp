;; title: Typed parameters
;; description: Say what a function takes, and see the mistake where it is made.
;; topic: The language
;; icon: types.svg

(defn order [(item :type String)
             &key (count 1 :type (Integer :min 1))] :returns String
  (str count " x " item))

(println (order "tea" :count 2))
(println (type-of 2.5))

; A wrong value says which parameter it was for
(try (order "coffee" :count 0)
  (catch System.Exception e (.Message e)))
(println (:message (first (check (order 42))))) ; without running
(println (:type (infer (order "tea"))) (count (unknowns)))
