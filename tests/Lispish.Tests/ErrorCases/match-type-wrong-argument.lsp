(deftype Element<T> (match-type T [E] (List E) E _ T))
(defn f [(x :type (Element (List Int32)))] x)
(f "a")
