(definterface Sized (Size [this] Int32))
(defunion shape (circle r) (square s)
  (:members (:implements Sized)))
