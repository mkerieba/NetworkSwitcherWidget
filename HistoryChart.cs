using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace NetworkSwitcherWidget
{
    /// <summary>
    /// Draws the recorded download/upload activity history for a time window.
    /// The horizontal axis is real time (UTC seconds), so gaps in the recorded
    /// data are not stretched.
    /// </summary>
    public sealed class HistoryChart : FrameworkElement
    {
        private static readonly Color DownColor = Color.FromRgb(0x5A, 0xA0, 0xFF);
        private static readonly Color UpColor = Color.FromRgb(0x4A, 0xDE, 0x80);

        private readonly Brush _gridBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
        private IReadOnlyList<HistorySample> _points = Array.Empty<HistorySample>();
        private long _start = 1;
        private long _end = 2;
        private double _peakKbps = 1;
        private double _gapSeconds = 15;

        public HistoryChart()
        {
            SnapsToDevicePixels = true;
            ClipToBounds = true;
        }

        public void SetSeries(
            IReadOnlyList<HistorySample>? points, DateTime startUtc, DateTime endUtc, double gapSeconds)
        {
            _points = points ?? Array.Empty<HistorySample>();
            _start = ActivityHistory.ToUnix(startUtc);
            _end = Math.Max(_start + 1, ActivityHistory.ToUnix(endUtc));
            _gapSeconds = Math.Max(1, gapSeconds);

            double peak = 0;
            for (int i = 0; i < _points.Count; i++)
            {
                double value = Math.Max(_points[i].D, _points[i].U);
                if (value > peak) peak = value;
            }
            _peakKbps = Math.Max(1, peak);
            InvalidateVisual();
        }

        public void Clear()
        {
            _points = Array.Empty<HistorySample>();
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
            if (_points.Count < 2) return;

            double span = Math.Max(1, _end - _start);
            double scale = h / _peakKbps * 0.92;
            DrawSeries(dc, w, h, span, scale, true, DownColor);
            DrawSeries(dc, w, h, span, scale, false, UpColor);
        }

        private void DrawSeries(
            DrawingContext dc, double w, double h, double span, double scale,
            bool download, Color color)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                bool figureOpen = false;
                long previousT = 0;
                for (int i = 0; i < _points.Count; i++)
                {
                    var p = _points[i];
                    if (figureOpen && (p.T - previousT) > _gapSeconds)
                        figureOpen = false;

                    double x = (p.T - _start) / span * w;
                    if (x < 0) x = 0;
                    else if (x > w) x = w;

                    double value = download ? p.D : p.U;
                    double y = h - value * scale;
                    if (y < 0) y = 0;
                    else if (y > h) y = h;

                    if (!figureOpen)
                    {
                        ctx.BeginFigure(new Point(x, y), false, false);
                        figureOpen = true;
                    }
                    else
                    {
                        ctx.LineTo(new Point(x, y), true, false);
                    }
                    previousT = p.T;
                }
            }

            var brush = new SolidColorBrush(color);
            brush.Freeze();
            var pen = new Pen(brush, 1.5);
            pen.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }
    }
}
