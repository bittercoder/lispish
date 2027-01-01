(defrecord r [(x :type (List String))])
(System.Text.Json.JsonSerializer:Deserialize<r> "{\"X\":[1]}")
