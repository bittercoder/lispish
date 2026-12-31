(defrecord r [(x :type (List Integer))])
(System.Text.Json.JsonSerializer:Deserialize<r> "{\"X\":\"a\"}")
