(needs output strings collections ordering errors)

; Rich output. A value that is displayable has a bundle: a map of media type to text, which always has "text/plain". A
; host that can draw a media type does, and one that cannot shows the plain text.

(defprotocol Displayable
  "What can be shown as more than text. A type that has display-bundle is displayed by a host that can draw what it gives."
  (display-bundle [x] "A map of media type to text, such as text/html, which must have text/plain, the text for a host that can draw none of the others."))

; A value that is only for showing: a bundle, and an id if it is to replace what was shown with the same one.
(defrecord displayed [bundle update-id])

(extend displayed Displayable
        (display-bundle [d] (:bundle d)))

(defn display
  "A value that is shown as data of a media type, such as text/html, with the data itself as the plain text."
  [mime data]
  (check-arg mime (string? mime) "a media type, such as \"text/html\"")
  (check-arg data (string? data) "a string")
  (displayed (if (= mime "text/plain") {"text/plain" data} {mime data "text/plain" data}) nil))

(defn show-mermaid
  "A value that is shown as the Mermaid diagram that the text describes, or as the text where it cannot be drawn."
  [text]
  (check-arg text (string? text) "a string")
  (display "text/vnd.mermaid" text))

(defn show-html
  "A value that is shown as the HTML that the text is, or as the markup itself where it cannot be drawn. A page draws it with scripts, handlers and addresses outside the page removed."
  [markup]
  (check-arg markup (string? markup) "a string")
  (display "text/html" markup))

(defn show-svg
  "A value that is shown as the SVG picture that the text is, or as the text where it cannot be drawn."
  [text]
  (check-arg text (string? text) "a string")
  (display "image/svg+xml" text))

; JSON, from data: maps (keys by their names), vectors and lists, strings, numbers, true, false and nil.
(defn %json-string [s]
  (let [text (-> (str s) (.Replace "\\" "\\\\") (.Replace "\"" "\\\"") (.Replace "\n" "\\n") (.Replace "\r" "\\r") (.Replace "\t" "\\t"))]
    (str "\"" (join (map (fn [c] (let [code (System.Convert:ToInt32 c)] (if (< code 32) (str "\\u" (.ToString code "x4")) (str c)))) (.ToCharArray text))) "\"")))

; A number as JSON writes it, the same in every culture; NaN and the infinities, which JSON has no way to write, are null.
(defn %json-number [x] :returns String
  (%assume String
           (let [text (.ToString x System.Globalization.CultureInfo:InvariantCulture)]
             (if (or (= text "NaN") (= text "Infinity") (= text "-Infinity")) "null" text))))

; Keys are written in the order of their names, as a map has none of its own, so that the same data is the same text.
(defn %json-key [k] :returns String
  (let [text (if (or (matches? Double k) (matches? System.Single k))
                 (%assume String (.ToString k System.Globalization.CultureInfo:InvariantCulture))
                 (str k))]
    (if (and (keyword? k) (.StartsWith text ":")) (.Substring text 1) text)))

(defn %json [x] :returns String
  (cond (nil? x) "null"
        (equals x true) "true"
        (equals x false) "false"
        (string? x) (%json-string x)
        (number? x) (%json-number x)
        (keyword? x) (%json-string (%json-key x))
        (hash-map? x) (str "{" (join "," (map (fn [k] (str (%json-string (%json-key k)) ":" (%json (get x k)))) (sort (fn [a b] (ordered? (%json-key a) (%json-key b))) (keys x)))) "}")
        (or (vector? x) (list? x) (instance? (typeof Lispish.ISequence) x)) (str "[" (join "," (map %json (expect (or Seq nil) x))) "]")
        :else (%json-string (str x))))

(defn show-json
  "A value that is shown as JSON, which a page draws as a tree that can be opened. The data is text that is JSON already, or maps, vectors, lists, strings, numbers, booleans and nil, which are written as JSON."
  [data]
  (display "application/json" (if (string? data) data (%json data))))

(defn show-frame
  "A value that is shown as a data frame with options. Without show-frame, a frame shows its first 50 rows. A page draws a table that sorts, and elsewhere it is ruled text."
  [frame & options
   &key (limit 50 "how many rows to show from the first, or nil for all of them")]
  (displayed (%frame-bundle frame options) nil))

; Pictures from bytes. A picture is told by the first bytes of it, and its data in a bundle is base64, as media types that
; are not text go.
(defn image-type
  "The media type of the picture that the bytes are, if they are a PNG, JPEG, GIF or WebP, otherwise nil."
  [bytes]
  (when (>= (.Length bytes) 4)
    (let [head (System.Convert:ToHexString bytes 0 (min 12 (.Length bytes)))]
      (cond (.StartsWith head "89504E470D0A1A0A") "image/png"
            (.StartsWith head "FFD8FF") "image/jpeg"
            (or (.StartsWith head "474946383961") (.StartsWith head "474946383761")) "image/gif"
            (and (.StartsWith head "52494646") (.EndsWith head "57454250")) "image/webp"
            :else nil))))

(defn %bytes? [x] (instance? (typeof System.Byte[]) x))

(defn %decode-base64 [text] :returns (or System.Byte[] nil)
  (%assume (or System.Byte[] nil)
           (try (System.Convert:FromBase64String text)
             (catch System.FormatException e nil))))

(defn %image [mime bytes]
  (displayed (hash-map "text/plain" (str "[" mime ", " (.Length bytes) " bytes]") mime (System.Convert:ToBase64String bytes)) nil))

(defn show-image
  "A value that is shown as a picture: (show-image bytes) or (show-image base64-text), or with the media type first, (show-image \"image/png\" data), which says it where the first bytes do not. The bytes are those of a PNG, JPEG, GIF or WebP file."
  [x & more]
  (let [mime (when (not (empty? more)) x)
        data (if (empty? more) x (first more))
        bytes (cond (%bytes? data) data
                    (string? data) (%decode-base64 data)
                    :else nil)]
    (let [found (if (some? bytes) (?? mime (image-type bytes)) nil)]
      (when (and (some? mime) (not (and (string? mime) (expect Boolean (.StartsWith mime "image/")))))
        (raise-error "show-image: the media type must be that of an image, such as image/png"))
      (when (= mime "image/svg+xml")
        (raise-error "show-image: an SVG is text, not base64; show it with show-svg"))
      (unless (some? found)
        (raise-error "show-image: expected the bytes of a PNG, JPEG, GIF or WebP picture, or text that is them in base64"))
      (%image found bytes))))

; Values that are displayed without being of a type of their own, such as the plain maps that describe a flow: a list of
; (test bundle-function) in the order they were registered, which is asked before the protocol.
(def %display-hooks (atom '()))

(defn register-display!
  "Makes every value for which (test value) is true displayable, as the bundle that (bundle value) gives; registering the same bundle function again replaces it. The test must not throw. For values that are plain data and so have no type to extend Displayable for."
  [test bundle] :returns (or Seq nil)
  (swap! %display-hooks
         (fn [(hooks :type (or (Seq (or Seq nil)) nil))] (append (filter (fn [(hook :type (or Seq nil))] (not (equals (second hook) bundle))) hooks) (list (list test bundle))))))

(defn %display-hook [value] :returns (or Seq nil)
  (%assume (or Seq nil)
           (first (filter (fn [(hook :type (or Seq nil))] ((first hook) value)) (%assume (or (Seq (or Seq nil)) nil) (deref %display-hooks))))))

(defn %displayable? [value] :returns Boolean (or (some? (%display-hook value)) (satisfies? Displayable value)))

(defn %bundle-of [value] :returns Any
  (let [hook (%display-hook value)]
    (if (some? hook) ((second hook) value) (display-bundle value))))

(defn update-display
  "The displayable value, shown so that it replaces what was shown before with the same id."
  [id value]
  (displayed (%bundle-of value) (str id)))

; The forms other than the plain text, by name, but with the images last: an image is a picture of what the others
; describe, so a host that can draw the description (a page, which draws Mermaid) takes the first, and one that is
; given pictures only (a terminal) takes them.
(defn %display-order [(keys :type (or Seq nil))] :returns (or Seq nil)
  (let [images (filter (fn [k] (.StartsWith k "image/")) keys)]
    (concat (sort (filter (fn [k] (not (.StartsWith k "image/"))) keys)) (sort images))))

; For a host to call: nil for a value that is not displayable, otherwise a list of its update id (or nil) and the pairs
; of media type and text, the plain text first. It is an error for the bundle to lack text/plain or to hold anything
; but text.
(defn %display-parts [value]
  (when (%displayable? value)
    (let [bundle (%bundle-of value)]
      (unless (and (hash-map? bundle) (string? (get bundle "text/plain")))
        (raise-error (str "display-bundle must give a map with text/plain as a string, got " (pr-str bundle))))
      (doseq [k (keys (expect Map bundle))]
        (unless (and (string? k) (string? (get bundle k)))
          (raise-error (str "display-bundle: media types and their data must be strings, got " (pr-str k)))))
      (list (if (displayed? value) (:update-id value) nil)
            (apply list
                   (map (fn [k] (list k (get bundle k)))
                        (cons "text/plain" (%display-order (filter (fn [k] (not (= k "text/plain"))) (keys (expect Map bundle)))))))))))

; A data frame (see the lispish.frames module) is shown as a table.
(register-display! (fn [x] (or (%frame? x) (%grouped-frame? x)))
                   (fn [frame] (%frame-bundle frame '())))

; Bytes that are the file of a picture are shown as one.
(register-display! (fn [x] (and (%bytes? x) (some? (image-type x))))
                   (fn [bytes] (:bundle (show-image bytes))))

; Pictures of ImageSharp and SkiaSharp, which are shown as PNG files.
(register-display! (fn [x] (Lispish.ImageEncoding:IsImage x))
                   (fn [image]
                     (let [png (Lispish.ImageEncoding:ToPng image)]
                       (if (some? png)
                           (:bundle (show-image png))
                           (hash-map "text/plain" (str "[" (.Name (.GetType image)) "]"))))))
