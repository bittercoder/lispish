(defn label [(text :type String)] text)

(def sizes [1 2 3])
(println (label (first (map inc sizes))))
