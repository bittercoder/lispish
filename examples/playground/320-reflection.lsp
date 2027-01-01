;; title: Reflection
;; description: Look inside a type to see what it has.
;; topic: .NET
;; icon: reflection.svg

(reflect System.Math :match "Sqrt")
; signature lists what a function takes
(map :name (:parameters (expect {:parameters (Seq {:name Any})} (first (expect (Seq Any) (signature map))))))
(defclass Person
  (property Name string)
  (property Age int))
; Reflection sees an ordinary .NET type
(map (fn [p] (.Name p))
     (.GetProperties (.GetType (new Person "Ada" 36))))
