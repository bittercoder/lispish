(defn shorten [(text :type System.Text.StringBuilder)]
  (set! (.Length text) "3"))
(shorten (new System.Text.StringBuilder))
