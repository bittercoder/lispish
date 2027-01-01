(defunion shape (circle (radius :type Double)) (dot))
(System.Text.Json.JsonSerializer:Deserialize<shape> "{\"$type\":\"blob\",\"radius\":1}")
