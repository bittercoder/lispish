;; title: Shapes
;; description: Say what a dictionary holds, and see which key is wrong.
;; topic: The language
;; icon: types.svg

(deftype Order {:id Integer :lines (List String)})

(defn summary [(order :type Order)]
  (str "order " (:id order) ": " (count (:lines order)) " lines"))

(println (summary {:id 7 :lines (list "tea" "cake")}))

; A wrong item says where it is
(try (summary {:id 8 :lines (list "tea" 2)})
  (catch System.Exception e (.Message e)))
