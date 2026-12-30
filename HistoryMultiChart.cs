using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Draws up to five historical curves (one per top application) over a
    /// uniformly sampled time range.
    /// </summary>
    public sealed class HistoryMultiChart : FrameworkElement
    {
        public const int SeriesCount = 5;

        private readonly double[][] _series = new double[SeriesCount][];
        private readonly Brush[] _brushes = new Brush[SeriesCount];
        private readonly Brush _gridBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
        private int _points;
        private double _peak = 1;

        public HistoryMultiChart()
        {
            for (int i = 0; i < SeriesCount; i++)
            {
                var brush = new SolidColorBrush(MultiLineChart.PaletteColors[i]);
                brush.Freeze();
                _brushes[i] = brush;
            }
            for (int i = 0; i < SeriesCount; i++) _series[i] = Array.Empty<double>();
            SnapsToDevicePixels = true;
            ClipToBounds = true;
        }

        public void SetSeries(IReadOnlyList<double[]> series, int points)
        {
            _points = Math.Max(0, points);
            double peak = 0;
            for (int s = 0; s < SeriesCount; s++)
            {
                double[]? source = s < series.Count ? series[s] : null;
                var values = new double[_points];
                if (source is not null)
                {
                    int count = Math.Min(_points, source.Length);
                    for (int i = 0; i < count; i++)
                    {
                        double v = source[i];
                        if (double.IsNaN(v) || v < 0) v = 0;
                        values[i] = v;
                        if (v > peak) peak = v;
                    }
                }
                _series[s] = values;
            }
            _peak = Math.Max(1, peak);
            InvalidateVisual();
        }

        public void Clear()
        {
            _points = 0;
            _peak = 1;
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
            if (_points < 2) return;

            double scale = h / _peak * 0.92;
            double step = w / (_points - 1);

            for (int s = 0; s < SeriesCount; s++)
            {
                double[] values = _series[s];
                if (values.Length < 2) continue;

                bool any = false;
                for (int i = 0; i < _points; i++)
                {
                    if (values[i] > 0) { any = true; break; }
                }
                if (!any) continue;

                var geometry = new StreamGeometry();
                using (var ctx = geometry.Open())
                {
                    for (int i = 0; i < _points; i++)
                    {
                        double x = i * step;
                        double y = h - values[i] * scale;
                        if (y < 0) y = 0;
                        else if (y > h) y = h;
                        if (i == 0) ctx.BeginFigure(new Point(x, y), false, false);
                        else ctx.LineTo(new Point(x, y), true, false);
                    }
                }
                var pen = new Pen(_brushes[s], 1.4);
                pen.Freeze();
                dc.DrawGeometry(null, pen, geometry);
            }
        }
    }
}
