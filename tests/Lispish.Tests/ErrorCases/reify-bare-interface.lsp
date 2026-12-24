(definterface IShape (Area (this) int))
(define s (reify IShape (Area (this) 1)))
