(defunion shape (circle (r :type Integer)) (square (side :type Integer)))
(System.Text.Json.JsonSerializer:Deserialize<shape> "{\"R\":1,\"$type\":\"circle\"}")
