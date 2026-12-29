;; title: Classes
;; description: Define real .NET classes and interfaces in Lispish.
;; topic: .NET
;; icon: classes.svg

(definterface IShape
  (Area [this] double))

(defclass Square
  (:implements IShape
    (Area [this] (* (.Side this) (.Side this))))
  (property Side double))

(.Area (new Square 3))

; A .NET method that takes an interface takes your class
(defclass ByLength
  (:implements System.Collections.Generic.IComparer<string>
    (Compare [this a b] (- (.Length a) (.Length b)))))
