(try
  (defunion S (A x) (B y)
    (:members (method N [this] Int32 1)
              (method N [this] Int32 2)))
  (catch System.Exception e (println "no S")))
(A 1)
