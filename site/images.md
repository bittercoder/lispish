# Images and binary data

A picture is bytes, and a bundle holds strings, so the data of a picture in a bundle is its bytes in *base64*, as it is
for Jupyter. The program works with bytes and the host with base64; `show-image` and the rules below do the change.

## Showing bytes

`show-image` takes the bytes of a PNG, JPEG, GIF or WebP file. It tells which from the first bytes, which `image-type`
also does:

```lisp
(define bytes (System.Convert:FromBase64String "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="))
(image-type bytes)
;=> "image/png"
(show-image bytes)
;=> [image/png, 70 bytes]
```

The plain text is what a host that cannot draw pictures shows, so it says what the value is and how big. A value that is
not a picture is an error, so a mistake is found when it is made and not when it is not drawn:

```lisp
(show-image "this is not a picture")
;error> show-image: expected the bytes of a PNG, JPEG, GIF or WebP picture, or text that is them in base64
```

## Bytes are displayed as a picture

An array of bytes that is a picture, such as the result of reading a file or an HTTP response, is displayable as it is,
without `show-image`:

```lisp
(System.Convert:FromBase64String "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")
;=> [image/png, 70 bytes]
```

An array that is not one of those four formats is shown as an array is. A picture in a form that `image-type` does not
know, a BMP say, is given to `show-image` with its media type, which a host that can draw it will:
`(show-image "image/bmp" bytes)`. The media type must be that of an image.

## Base64 text

Text that is base64, from a web API or a file, is given to `show-image` as it is. With the media type first, it is not
tested against the first bytes, so use it for a type that `image-type` does not know:

```lisp
(show-image "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==")
;=> [image/png, 70 bytes]
```

## The pictures of .NET libraries

A picture object of a library that Lispish knows is displayable too, encoded as a PNG when it is shown:

- **ImageSharp**: `SixLabors.ImageSharp.Image`, of any pixel type.
- **SkiaSharp**: `SKImage` and `SKBitmap`.

Lispish does not depend on the libraries. A picture is known by the name of its type, and encoded by calling the library,
so a program that has loaded one can show what it draws with nothing more. A picture that the library cannot encode, a
disposed one for instance, is shown as text, such as `[Image`1]`, and is not an error.

```lisp no-run
(import SixLabors.ImageSharp)
(define img (Image:Load "photo.jpg"))
img
```

## Where it is drawn

A page draws the picture inline, scaled to fit. A terminal that shows images draws a PNG as it is, and makes a JPEG, GIF or
WebP into a PNG first ([in a terminal](displayables-terminal.md)). Anywhere else it is the plain text,
`[image/png, 70 bytes]`.
