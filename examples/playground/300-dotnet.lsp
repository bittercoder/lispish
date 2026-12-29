;; title: Use .NET
;; description: Create objects, call methods and use LINQ.
;; topic: .NET
;; icon: dotnet.svg

; Type:Member is static, .Member is called on an object
(System.Math:Max 3 7)
(.ToUpper "lispish")

(def ages (new System.Collections.Generic.SortedDictionary<string,int>))
(set! (.Item ages "Grace") 45)
(set! (.Item ages "Ada") 36)
(doseq [entry ages]
  (println (.Key entry) "is" (.Value entry)))

; LINQ works on Lispish lists
(.Sum (list 1 2 3 4))
(.DayOfWeek (new System.DateOnly 2027 3 14))
