(defn total [(orders :type (Vector {:total Int32}))] orders)
(def mine [{:total 1} {:total "2"}])
(total mine)
