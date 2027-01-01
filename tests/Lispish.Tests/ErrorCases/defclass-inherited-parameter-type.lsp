(definterface IShape
  (Area [this (scale Int32)] Double))
(defclass Square (:implements IShape
  (Area [this (scale String)] 1.0)))
