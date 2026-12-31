(deftype Pair<A,B> (Tuple A B))

(defn swap [(pair :type (Pair Integer))] pair)
