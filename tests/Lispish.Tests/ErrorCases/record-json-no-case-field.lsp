(module shapes)
(defunion tree-shape (circle (r :type Integer)) (square (side :type Integer)))
(defrecord drawing [(main :type tree-shape)])
(System.Text.Json.JsonSerializer:Deserialize<drawing> "{\"Main\":{\"R\":1}}")
