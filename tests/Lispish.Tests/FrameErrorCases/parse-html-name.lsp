(require lispish.frames :as f)
(f/parse-html "<table id=sales><tr><td>1</table>" :table "sale")
