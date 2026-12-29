using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace FinanceTracker.View.Icons;

internal static class SvgPathParser
{
    public static PathGeometry Parse(string data)
    {
        var geometry = new PathGeometry();
        if (string.IsNullOrWhiteSpace(data))
        {
            geometry.Freeze();
            return geometry;
        }

        var reader = new PathDataReader(data);
        PathFigure? figure = null;
        var current = new Point(0, 0);
        var figureStart = new Point(0, 0);
        Point? lastCubicControl = null;
        Point? lastQuadControl = null;
        char command = '\0';

        while (reader.HasMore)
        {
            if (reader.TryReadCommand(out char nextCommand))
            {
                command = nextCommand;
            }
            else if (command == '\0')
            {
                break;
            }

            switch (command)
            {
                case 'M':
                case 'm':
                {
                    bool isRelative = command == 'm';
                    double x = reader.ReadNumber();
                    double y = reader.ReadNumber();
                    current = isRelative ? new Point(current.X + x, current.Y + y) : new Point(x, y);
                    figureStart = current;
                    figure = new PathFigure { StartPoint = current, IsFilled = true, IsClosed = false };
                    geometry.Figures.Add(figure);
                    lastCubicControl = null;
                    lastQuadControl = null;
                    // Subsequent coordinate pairs after M/m are implicit lineto commands per SVG spec.
                    command = isRelative ? 'l' : 'L';
                    break;
                }
                case 'L':
                case 'l':
                {
                    figure ??= StartDefaultFigure(geometry, current);
                    bool isRelative = command == 'l';
                    double x = reader.ReadNumber();
                    double y = reader.ReadNumber();
                    current = isRelative ? new Point(current.X + x, current.Y + y) : new Point(x, y);
                    figure.Segments.Add(new LineSegment(current, true));
                    lastCubicControl = null;
                    lastQuadControl = null;
                    break;
                }
                case 'H':
                case 'h':
                {
                    figure ??= StartDefaultFigure(geometry, current);
                    double x = reader.ReadNumber();
                    current = new Point(command == 'h' ? current.X + x : x, current.Y);
                    figure.Segments.Add(new LineSegment(current, true));
                    lastCubicControl = null;
                    lastQuadControl = null;
                    break;
                }
                case 'V':
                case 'v':
                {
                    figure ??= StartDefaultFigure(geometry, current);
                    double y = reader.ReadNumber();
                    current = new Point(current.X, command == 'v' ? current.Y + y : y);
                    figure.Segments.Add(new LineSegment(current, true));
                    lastCubicControl = null;
                    lastQuadControl = null;
                    break;
                }
                case 'C':
                case 'c':
                {
                    figure ??= StartDefaultFigure(geometry, current);
                    bool isRelative = command == 'c';
                    var p1 = ReadPoint(ref reader, current, isRelative);
                    var p2 = ReadPoint(ref reader, current, isRelative);
                    var end = ReadPoint(ref reader, current, isRelative);
                    figure.Segments.Add(new BezierSegment(p1, p2, end, true));
                    lastCubicControl = p2;
                    lastQuadControl = null;
                    current = end;
                    break;
                }
                case 'S':
                case 's':
                {
                    figure ??= StartDefaultFigure(geometry, current);
                    bool isRelative = command == 's';
                    var p1 = lastCubicControl.HasValue ? Reflect(lastCubicControl.Value, current) : current;
                    var p2 = ReadPoint(ref reader, current, isRelative);
                    var end = ReadPoint(ref reader, current, isRelative);
                    figure.Segments.Add(new BezierSegment(p1, p2, end, true));
                    lastCubicControl = p2;
                    lastQuadControl = null;
                    current = end;
                    break;
                }
                case 'Q':
                case 'q':
                {
                    figure ??= StartDefaultFigure(geometry, current);
                    bool isRelative = command == 'q';
                    var ctrl = ReadPoint(ref reader, current, isRelative);
                    var end = ReadPoint(ref reader, current, isRelative);
                    figure.Segments.Add(new QuadraticBezierSegment(ctrl, end, true));
                    lastQuadControl = ctrl;
                    lastCubicControl = null;
                    current = end;
                    break;
                }
                case 'T':
                case 't':
                {
                    figure ??= StartDefaultFigure(geometry, current);
                    bool isRelative = command == 't';
                    var ctrl = lastQuadControl.HasValue ? Reflect(lastQuadControl.Value, current) : current;
                    var end = ReadPoint(ref reader, current, isRelative);
                    figure.Segments.Add(new QuadraticBezierSegment(ctrl, end, true));
                    lastQuadControl = ctrl;
                    lastCubicControl = null;
                    current = end;
                    break;
                }
                case 'A':
                case 'a':
                {
                    figure ??= StartDefaultFigure(geometry, current);
                    bool isRelative = command == 'a';
                    double rx = Math.Abs(reader.ReadNumber());
                    double ry = Math.Abs(reader.ReadNumber());
                    double rotation = reader.ReadNumber();
                    bool isLargeArc = reader.ReadFlag();
                    bool sweepClockwise = reader.ReadFlag();
                    var end = ReadPoint(ref reader, current, isRelative);

                    if (rx == 0 || ry == 0)
                    {
                        figure.Segments.Add(new LineSegment(end, true));
                    }
                    else
                    {
                        figure.Segments.Add(new ArcSegment(
                            end,
                            new Size(rx, ry),
                            rotation,
                            isLargeArc,
                            sweepClockwise ? SweepDirection.Clockwise : SweepDirection.Counterclockwise,
                            true));
                    }

                    lastCubicControl = null;
                    lastQuadControl = null;
                    current = end;
                    break;
                }
                case 'Z':
                case 'z':
                {
                    if (figure is not null)
                    {
                        figure.IsClosed = true;
                        current = figureStart;
                    }

                    lastCubicControl = null;
                    lastQuadControl = null;
                    command = '\0';
                    break;
                }
                default:
                    throw new FormatException($"Unsupported SVG path command '{command}'.");
            }
        }

        geometry.Freeze();
        return geometry;
    }

    private static PathFigure StartDefaultFigure(PathGeometry geometry, Point start)
    {
        var figure = new PathFigure { StartPoint = start, IsFilled = true, IsClosed = false };
        geometry.Figures.Add(figure);
        return figure;
    }

    private static Point ReadPoint(ref PathDataReader reader, Point current, bool isRelative)
    {
        double x = reader.ReadNumber();
        double y = reader.ReadNumber();
        return isRelative ? new Point(current.X + x, current.Y + y) : new Point(x, y);
    }

    private static Point Reflect(Point control, Point origin) =>
        new((2 * origin.X) - control.X, (2 * origin.Y) - control.Y);

    private ref struct PathDataReader
    {
        private readonly ReadOnlySpan<char> _text;
        private int _index;

        public PathDataReader(string text)
        {
            _text = text.AsSpan();
            _index = 0;
            SkipSeparators();
        }

        public bool HasMore => _index < _text.Length;

        public bool TryReadCommand(out char command)
        {
            SkipSeparators();
            if (_index < _text.Length && char.IsLetter(_text[_index]))
            {
                command = _text[_index++];
                SkipSeparators();
                return true;
            }

            command = '\0';
            return false;
        }

        public bool ReadFlag()
        {
            SkipSeparators();
            if (_index >= _text.Length || (_text[_index] != '0' && _text[_index] != '1'))
            {
                throw new FormatException($"Expected SVG arc flag at index {_index}.");
            }

            bool value = _text[_index++] == '1';
            SkipSeparators();
            return value;
        }

        public double ReadNumber()
        {
            SkipSeparators();
            int start = _index;

            if (_index < _text.Length && (_text[_index] == '+' || _text[_index] == '-'))
            {
                _index++;
            }

            bool hasDecimalPoint = false;
            bool hasDigits = false;

            while (_index < _text.Length)
            {
                char ch = _text[_index];
                if (char.IsDigit(ch))
                {
                    hasDigits = true;
                    _index++;
                }
                else if (ch == '.' && !hasDecimalPoint)
                {
                    hasDecimalPoint = true;
                    _index++;
                }
                else
                {
                    break;
                }
            }

            if (hasDigits && _index < _text.Length && (_text[_index] == 'e' || _text[_index] == 'E'))
            {
                _index++;
                if (_index < _text.Length && (_text[_index] == '+' || _text[_index] == '-'))
                {
                    _index++;
                }

                while (_index < _text.Length && char.IsDigit(_text[_index]))
                {
                    _index++;
                }
            }

            if (!hasDigits)
            {
                throw new FormatException($"Expected number in SVG path at index {start}.");
            }

            var slice = _text.Slice(start, _index - start);
            double value = double.Parse(slice, NumberStyles.Float, CultureInfo.InvariantCulture);
            SkipSeparators();
            return value;
        }

        private void SkipSeparators()
        {
            while (_index < _text.Length && (char.IsWhiteSpace(_text[_index]) || _text[_index] == ','))
            {
                _index++;
            }
        }
    }
}

