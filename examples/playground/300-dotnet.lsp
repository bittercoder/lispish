;; title: Use .NET
;; description: Create objects, call methods and set properties.
;; topic: .NET
;; icon: dotnet.svg

; Type:Member is the preferred way to name a static method,
; but Type.Member works too. .Member is called on an object
(System.Math:Max 3 7)
(.ToUpper "lispish")

; import gives a type its short name
(import (System.Collections.Generic SortedDictionary))
(def ages (new SortedDictionary<string,int>))
(set! (.Item ages "Grace") 45)
(set! (.Item ages "Ada") 36)
(doseq [entry ages]
  (println (.Key entry) "is" (.Value entry)))

(.ToString (.DayOfWeek (new System.DateOnly 2027 3 14)))
