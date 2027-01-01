(defrecord r [(m :type (Map Integer String))])
(System.Text.Json.JsonSerializer:Deserialize<r> "{\"M\":{\"1 2\":\"a\"}}")
