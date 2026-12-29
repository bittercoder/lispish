;; title: Reflection
;; description: Look inside a type to see what it has.
;; topic: .NET
;; icon: reflection.svg

; reflect lists the members of a type whose names match
(reflect System.Math :match "Sqrt")
(reflect System.String :match "Trim")

(defclass Person
  (property Name string)
  (property Age int))

; Reflection sees an ordinary .NET type
(map (fn [p] (.Name p))
     (.GetProperties (.GetType (new Person "Ada" 36))))
