(definterface Named (Name [this] string))
(defclass A
  (:implements Named
    (Name [this] 5)))
