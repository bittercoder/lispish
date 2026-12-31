;; title: Protocols
;; description: Ask for anything that can do a job, and check what it gives.
;; topic: Types
;; icon: types.svg

(defprotocol Show (show [x (indent :type Integer)] :returns String))
(extend int Show (show [x indent] (str indent ": " x)))

(defn print-all [(xs :type (List Show))]
  (map (fn [x] (show x 2)) xs))

(println (print-all (list 1 2)))
(try (print-all (list "tea"))
  (catch System.Exception e (.Message e)))
