(try (println "x")
  (catch String e (println e))
  (catch System.Exception e (println e)))
