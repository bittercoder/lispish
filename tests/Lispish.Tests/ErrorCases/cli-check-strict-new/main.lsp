(language :types :strict)
(defn shout [(text :type String)] :returns nil (println text))
(def greeting (new System.Text.StringBuilder "hello"))
(shout greeting)
