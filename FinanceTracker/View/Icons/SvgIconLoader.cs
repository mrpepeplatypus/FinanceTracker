using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Resources;
using System.Windows;
using System.Windows.Media;
using System.Xml.Linq;

namespace FinanceTracker.View.Icons;

public static class SvgIconLoader
{
    private const string DefaultStrokeHex = "#D8D8D8";
    private static readonly Brush DefaultThemeBrush = CreateFrozenBrush(DefaultStrokeHex);
    private static readonly ConcurrentDictionary<string, DrawingImage?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static DrawingImage? GetIcon(string? iconKey)
    {
        if (string.IsNullOrWhiteSpace(iconKey))
        {
            return null;
        }

        string normalized = iconKey.Trim().ToLowerInvariant();
        return Cache.GetOrAdd(normalized, LoadIconFromResources);
    }

    public static DrawingImage ParseSvg(Stream stream, Brush? themeBrush = null)
    {
        var effectiveBrush = themeBrush ?? DefaultThemeBrush;
        var doc = XDocument.Load(stream);
        var root = doc.Root ?? throw new InvalidDataException("SVG document has no root element.");

        var viewBox = ParseViewBox(root.Attribute("viewBox")?.Value);
        var inherited = SvgStyleState.FromElement(root, SvgStyleState.Default);

        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(viewBox)));
        AppendElements(root, inherited, effectiveBrush, group);

        var image = new DrawingImage(group);
        image.Freeze();
        return image;
    }

    private static DrawingImage? LoadIconFromResources(string iconKey)
    {
        using var stream = OpenIconResourceStream(iconKey);
        if (stream is null)
        {
            return null;
        }

        return ParseSvg(stream);
    }

    private static Stream? OpenIconResourceStream(string iconKey)
    {
        string relativePath = $"icons/{iconKey}.svg";

        if (Application.Current is not null)
        {
            try
            {
                var uri = new Uri($"pack://application:,,,/FinanceTracker;component/Icons/{iconKey}.svg", UriKind.Absolute);
                var resourceInfo = Application.GetResourceStream(uri);
                if (resourceInfo?.Stream is not null)
                {
                    return resourceInfo.Stream;
                }
            }
            catch (IOException)
            {
            }
        }

        // Fallback to the compiled BAML/resource container when no WPF Application instance is running.
        var assembly = typeof(SvgIconLoader).Assembly;
        using var manifestStream = assembly.GetManifestResourceStream("FinanceTracker.g.resources");
        if (manifestStream is null)
        {
            return null;
        }

        using var reader = new ResourceReader(manifestStream);
        foreach (DictionaryEntry entry in reader)
        {
            if (entry.Key is string key &&
                string.Equals(key, relativePath, StringComparison.OrdinalIgnoreCase) &&
                entry.Value is Stream entryStream)
            {
                var copy = new MemoryStream();
                entryStream.CopyTo(copy);
                copy.Position = 0;
                return copy;
            }
        }

        return null;
    }

    private static void AppendElements(
        XElement parent,
        SvgStyleState inherited,
        Brush themeBrush,
        DrawingGroup target)
    {
        foreach (var element in parent.Elements())
        {
            string localName = element.Name.LocalName;
            var style = SvgStyleState.FromElement(element, inherited);

            if (string.Equals(localName, "g", StringComparison.OrdinalIgnoreCase))
            {
                AppendElements(element, style, themeBrush, target);
                continue;
            }

            Geometry? geometry = CreateGeometry(element, localName);
            if (geometry is null)
            {
                continue;
            }

            var fillBrush = ResolveBrush(style.Fill, themeBrush);
            var strokeBrush = ResolveBrush(style.Stroke, themeBrush);
            Pen? pen = null;
            if (strokeBrush is not null && style.StrokeWidth > 0)
            {
                pen = new Pen(strokeBrush, style.StrokeWidth)
                {
                    StartLineCap = style.LineCap,
                    EndLineCap = style.LineCap,
                    LineJoin = style.LineJoin
                };
                pen.Freeze();
            }

            if (fillBrush is null && pen is null)
            {
                continue;
            }

            target.Children.Add(new GeometryDrawing(fillBrush, pen, geometry));
        }
    }

    private static Geometry? CreateGeometry(XElement element, string localName)
    {
        switch (localName.ToLowerInvariant())
        {
            case "path":
            {
                string? d = element.Attribute("d")?.Value;
                return string.IsNullOrWhiteSpace(d) ? null : SvgPathParser.Parse(d);
            }
            case "circle":
            {
                double cx = ParseDouble(element.Attribute("cx")?.Value);
                double cy = ParseDouble(element.Attribute("cy")?.Value);
                double r = ParseDouble(element.Attribute("r")?.Value);
                if (r <= 0)
                {
                    return null;
                }

                var ellipse = new EllipseGeometry(new Point(cx, cy), r, r);
                ellipse.Freeze();
                return ellipse;
            }
            case "ellipse":
            {
                double cx = ParseDouble(element.Attribute("cx")?.Value);
                double cy = ParseDouble(element.Attribute("cy")?.Value);
                double rx = ParseDouble(element.Attribute("rx")?.Value);
                double ry = ParseDouble(element.Attribute("ry")?.Value);
                if (rx <= 0 || ry <= 0)
                {
                    return null;
                }

                var ellipse = new EllipseGeometry(new Point(cx, cy), rx, ry);
                ellipse.Freeze();
                return ellipse;
            }
            case "rect":
            {
                double x = ParseDouble(element.Attribute("x")?.Value);
                double y = ParseDouble(element.Attribute("y")?.Value);
                double width = ParseDouble(element.Attribute("width")?.Value);
                double height = ParseDouble(element.Attribute("height")?.Value);
                if (width <= 0 || height <= 0)
                {
                    return null;
                }

                string? rxRaw = element.Attribute("rx")?.Value;
                string? ryRaw = element.Attribute("ry")?.Value;
                double rx = rxRaw is not null ? ParseDouble(rxRaw) : ryRaw is not null ? ParseDouble(ryRaw) : 0;
                double ry = ryRaw is not null ? ParseDouble(ryRaw) : rx;
                rx = Math.Min(Math.Max(0, rx), width / 2.0);
                ry = Math.Min(Math.Max(0, ry), height / 2.0);

                var rect = new RectangleGeometry(new Rect(x, y, width, height), rx, ry);
                rect.Freeze();
                return rect;
            }
            case "line":
            {
                double x1 = ParseDouble(element.Attribute("x1")?.Value);
                double y1 = ParseDouble(element.Attribute("y1")?.Value);
                double x2 = ParseDouble(element.Attribute("x2")?.Value);
                double y2 = ParseDouble(element.Attribute("y2")?.Value);
                var line = new LineGeometry(new Point(x1, y1), new Point(x2, y2));
                line.Freeze();
                return line;
            }
            case "polyline":
            case "polygon":
            {
                var points = ParsePoints(element.Attribute("points")?.Value);
                if (points.Count < 2)
                {
                    return null;
                }

                var figure = new PathFigure
                {
                    StartPoint = points[0],
                    IsFilled = true,
                    IsClosed = string.Equals(localName, "polygon", StringComparison.OrdinalIgnoreCase)
                };
                figure.Segments.Add(new PolyLineSegment(points.Skip(1), true));
                var poly = new PathGeometry(new[] { figure });
                poly.Freeze();
                return poly;
            }
            default:
                return null;
        }
    }

    private static List<Point> ParsePoints(string? raw)
    {
        var result = new List<Point>();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return result;
        }

        var parts = raw.Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i + 1 < parts.Length; i += 2)
        {
            if (double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
                double.TryParse(parts[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y))
            {
                result.Add(new Point(x, y));
            }
        }

        return result;
    }

    private static Rect ParseViewBox(string? raw)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var parts = raw.Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4 &&
                double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x) &&
                double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y) &&
                double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double width) &&
                double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double height) &&
                width > 0 &&
                height > 0)
            {
                return new Rect(x, y, width, height);
            }
        }

        return new Rect(0, 0, 24, 24);
    }

    private static Brush? ResolveBrush(string? paint, Brush themeBrush)
    {
        if (string.IsNullOrWhiteSpace(paint) || string.Equals(paint, "none", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string trimmed = paint.Trim();
        if (string.Equals(trimmed, "#000", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "#000000", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "black", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "currentColor", StringComparison.OrdinalIgnoreCase))
        {
            return themeBrush;
        }

        return CreateFrozenBrush(trimmed);
    }

    private static Brush CreateFrozenBrush(string colorValue)
    {
        var color = (Color)ColorConverter.ConvertFromString(colorValue);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static double ParseDouble(string? raw, double fallback = 0) =>
        double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : fallback;

    private readonly record struct SvgStyleState(
        string? Fill,
        string? Stroke,
        double StrokeWidth,
        PenLineCap LineCap,
        PenLineJoin LineJoin)
    {
        public static SvgStyleState Default { get; } = new(
            Fill: "none",
            Stroke: "#000000",
            StrokeWidth: 1.5,
            LineCap: PenLineCap.Round,
            LineJoin: PenLineJoin.Round);

        public static SvgStyleState FromElement(XElement element, SvgStyleState inherited)
        {
            string? fill = element.Attribute("fill")?.Value ?? inherited.Fill;
            string? stroke = element.Attribute("stroke")?.Value ?? inherited.Stroke;
            double strokeWidth = element.Attribute("stroke-width")?.Value is { } sw
                ? ParseDouble(sw, inherited.StrokeWidth)
                : inherited.StrokeWidth;

            PenLineCap lineCap = element.Attribute("stroke-linecap")?.Value?.ToLowerInvariant() switch
            {
                "butt" => PenLineCap.Flat,
                "square" => PenLineCap.Square,
                "round" => PenLineCap.Round,
                _ => inherited.LineCap
            };

            PenLineJoin lineJoin = element.Attribute("stroke-linejoin")?.Value?.ToLowerInvariant() switch
            {
                "miter" => PenLineJoin.Miter,
                "bevel" => PenLineJoin.Bevel,
                "round" => PenLineJoin.Round,
                _ => inherited.LineJoin
            };

            return new SvgStyleState(fill, stroke, strokeWidth, lineCap, lineJoin);
        }
    }
}

