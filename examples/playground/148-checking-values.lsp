;; title: Checking values
;; description: Check data that arrives, and see what doesn't fit.
;; topic: The language
;; icon: types.svg

(def prices (list {:total 1M} {:total "12.50"}))

(println (matches? (List {:total Decimal}) prices))
(println (explain (List {:total Decimal}) prices))
(println (fits? Integer Number))
(try (expect (List {:total Decimal}) prices)
  (catch System.Exception e (println (.Message e))))
