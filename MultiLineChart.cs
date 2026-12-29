using System;
using System.Windows;
using System.Windows.Media;

namespace NetworkSwitcherWidget
{
    /// <summary>Draws up to five live speed curves sharing one scale.</summary>
    public sealed class MultiLineChart : FrameworkElement
    {
        public const int SeriesCount = 5;
        private const int Capacity = 120;

        public static readonly Color[] PaletteColors =
        {
            Color.FromRgb(0x5A, 0xA0, 0xFF),
            Color.FromRgb(0x4A, 0xDE, 0x80),
            Color.FromRgb(0xF5, 0x9E, 0x0B),
            Color.FromRgb(0xF4, 0x72, 0xB6),
            Color.FromRgb(0xA7, 0x8B, 0xFA)
        };

        private readonly double[][] _series = new double[SeriesCount][];
        private readonly Brush[] _brushes = new Brush[SeriesCount];
        private readonly Brush _gridBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
        private int _count;
        private double _peakKbps = 1;

        public MultiLineChart()
        {
            for (int i = 0; i < SeriesCount; i++)
            {
                _series[i] = new double[Capacity];
                var brush = new SolidColorBrush(PaletteColors[i]);
                brush.Freeze();
                _brushes[i] = brush;
            }
            SnapsToDevicePixels = true;
            ClipToBounds = true;
        }

        /// <summary>
        /// Adds one sample for every series. Set <paramref name="reset"/>[i] when
        /// series i now represents a different application (its history clears).
        /// </summary>
        public void Push(double[] values, bool[]? reset = null)
        {
            for (int s = 0; s < SeriesCount; s++)
            {
                double[] arr = _series[s];
                if (reset is not null && s < reset.Length && reset[s])
                    Array.Clear(arr, 0, Capacity);

                for (int i = Capacity - 1; i > 0; i--) arr[i] = arr[i - 1];
                arr[0] = s < values.Length ? Math.Max(0, values[s]) : 0;
            }

            double max = 0;
            int window = Math.Min(_count + 1, Capacity);
            for (int s = 0; s < SeriesCount; s++)
                for (int i = 0; i < window; i++)
                    if (_series[s][i] > max) max = _series[s][i];

            if (max > _peakKbps) _peakKbps = max;
            else _peakKbps = Math.Max(1, _peakKbps * 0.97); // slow decay so the scale relaxes

            _count = Math.Min(_count + 1, Capacity);
            InvalidateVisual();
        }

        public void Reset()
        {
            for (int s = 0; s < SeriesCount; s++) Array.Clear(_series[s], 0, Capacity);
            _count = 0;
            _peakKbps = 1;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 1 || h <= 1) return;

            var gridPen = new Pen(_gridBrush, 1);
            for (int i = 1; i < 4; i++)
            {
                double y = h - h * i / 4.0;
                dc.DrawLine(gridPen, new Point(0, y), new Point(w, y));
            }
            if (_count < 2) return;

            double step = w / (Capacity - 1);
            double scale = h / _peakKbps * 0.92;

            for (int s = 0; s < SeriesCount; s++)
            {
                bool any = false;
                for (int i = 0; i < _count; i++)
                {
                    if (_series[s][i] > 0) { any = true; break; }
                }
                if (!any) continue;

                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    bool started = false;
                    for (int i = 0; i < _count; i++)
                    {
                        double x = (Capacity - 1 - i) * step;
                        double y = h - _series[s][i] * scale;
                        if (y < 0) y = 0;
                        if (y > h) y = h;
                        if (!started)
                        {
                            ctx.BeginFigure(new Point(x, y), false, false);
                            started = true;
                        }
                        else
                        {
                            ctx.LineTo(new Point(x, y), true, false);
                        }
                    }
                }
                var pen = new Pen(_brushes[s], 1.4);
                pen.Freeze();
                dc.DrawGeometry(null, pen, geo);
            }
        }
    }
}
