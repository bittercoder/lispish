using Lispish;

// Stand-ins for the types of the imaging libraries, which Lispish finds by their names and does not depend on.
namespace SixLabors.ImageSharp
{
    public abstract class Image { }
    public sealed class Image<TPixel> : Image { }
    public sealed class FakeImage : Image { }

    public static class ImageExtensions
    {
        public static void SaveAsPng(this Image image, Stream stream) => stream.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4]);
    }
}

namespace SkiaSharp
{
    public enum SKEncodedImageFormat { Bmp, Gif, Ico, Jpeg, Png }

    public sealed class SKData(byte[] bytes)
    {
        public byte[] ToArray() => bytes;
    }

    public sealed class SKImage
    {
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
        public void NothingElseIsAnImage()
        {
            Assert.False(ImageEncoding.IsImage("text"));
            Assert.False(ImageEncoding.IsImage(null));
            Assert.False(ImageEncoding.IsImage(new object()));
            Assert.Null(ImageEncoding.ToPng(42));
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
