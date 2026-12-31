(def total (atom 0))
(defn now []
  (declare pure)
  @total)
