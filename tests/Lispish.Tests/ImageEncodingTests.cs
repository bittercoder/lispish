using Lispish;

// Stand-ins for the types of the imaging libraries, which Lispish finds by their names and does not depend on.
namespace SixLabors.ImageSharp
{
    public abstract class Image { }
    public sealed class Image<TPixel> : Image { }
    public sealed class FakeImage : Image { }
    public sealed class BrokenImage : Image { }

    public static class ImageExtensions
    {
        public static void SaveAsPng(this Image image, Stream stream) =>
            _ = image is BrokenImage ? throw new InvalidOperationException("disposed") : Write(stream);

        private static int Write(Stream stream) { stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4]); return 0; }
    }
}

namespace SkiaSharp
{
    public enum SKEncodedImageFormat { Bmp, Gif, Ico, Jpeg, Png }

    public sealed class SKData(byte[] bytes) : IDisposable
    {
        [ThreadStatic] public static int Disposed;
        public byte[] ToArray() => bytes;
        public void Dispose() => Disposed++;
    }

    public sealed class SKBitmap { }

    public sealed class SKImage : IDisposable
    {
        [ThreadStatic] public static int Disposed;
        public static SKImage FromBitmap(SKBitmap bitmap) => new();
        public void Dispose() => Disposed++;

        public SKData Encode(SKEncodedImageFormat format, int quality) =>
            new(format == SKEncodedImageFormat.Png ? [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 9, 9, 9] : []);
    }
}

namespace Lispish.Tests
{
    public class ImageEncodingTests
    {
        private static readonly byte[] Header = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        [Fact]
        public void AnImageSharpImageIsEncodedAsPng()
        {
            var png = ImageEncoding.ToPng(new SixLabors.ImageSharp.Image<int>());
            Assert.NotNull(png);
            Assert.Equal(Header, png![..8]);
        }

        [Fact]
        public void ASkiaImageIsEncodedAsPng() =>
            Assert.Equal(Header, ImageEncoding.ToPng(new SkiaSharp.SKImage())![..8]);

        [Fact]
        public void WhatSkiaMakesToEncodeABitmapIsDisposed()
        {
            var (images, data) = (SkiaSharp.SKImage.Disposed, SkiaSharp.SKData.Disposed);
            Assert.Equal(Header, ImageEncoding.ToPng(new SkiaSharp.SKBitmap())![..8]);
            Assert.Equal(images + 1, SkiaSharp.SKImage.Disposed);
            Assert.Equal(data + 1, SkiaSharp.SKData.Disposed);
        }

        [Fact]
        public void NothingElseIsAnImage()
        {
            Assert.False(ImageEncoding.IsImage("text"));
            Assert.False(ImageEncoding.IsImage(null));
            Assert.False(ImageEncoding.IsImage(new object()));
            Assert.Null(ImageEncoding.ToPng(42));
        }

        [Fact]
        public void AnImageThatCannotBeEncodedIsDisplayedAsTextAndNotAnError()
        {
            using var evaluator = new Evaluator();
            var display = evaluator.DisplayOf(evaluator.EvalAll("(new SixLabors.ImageSharp.BrokenImage)"));
            Assert.NotNull(display);
            Assert.Single(display!.Bundle);
            Assert.Equal("[BrokenImage]", display.PlainText);
        }

        [Fact]
        public void AnImageObjectIsDisplayedAsAPicture()
        {
            using var evaluator = new Evaluator();
            var display = evaluator.DisplayOf(evaluator.EvalAll("(new SixLabors.ImageSharp.FakeImage)"));
            Assert.NotNull(display);
            Assert.Equal("image/png", display!.Bundle[1].Key);
        }
    }
}
