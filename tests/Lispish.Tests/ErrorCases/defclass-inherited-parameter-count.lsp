(definterface IShape
  (Scale [this (factor Int32)] Int32))
(defclass Box (:implements IShape
  (Scale [this a b] a)))
