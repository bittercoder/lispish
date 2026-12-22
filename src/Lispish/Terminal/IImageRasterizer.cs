namespace Lispish.Terminal;

/// <summary>The pixels a picture is to have: its width, and how many pixels there are to a CSS pixel (the cells of a terminal tell it).</summary>
public sealed record RasterSize(int Width, double Scale);

/// <summary>Turns data of a media type, such as an SVG or a Mermaid diagram, into a PNG that a terminal can draw.</summary>
public interface IImageRasterizer
{
    /// <summary>Whether this can draw data of the media type (and has what it needs to, such as a tool on the path).</summary>
    bool CanRasterize(string mediaType);

    /// <summary>The PNG of the data, or null if it could not be drawn. With a size it is drawn at those pixels, otherwise as it likes.</summary>
    byte[]? Rasterize(string mediaType, string data, RasterSize? size = null);
}
