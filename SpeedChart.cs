using System;
using System.Windows;
using System.Windows.Media;

namespace NetworkSwitcherWidget
{
    /// <summary>Draws live download/upload speed curves.</summary>
    public sealed class SpeedChart : FrameworkElement
    {
        private const int Capacity = 120;
        private readonly double[] _down = new double[Capacity];
        private readonly double[] _up = new double[Capacity];
        private int _count;
        private double _peakKbps = 1;

        public Brush DownBrush { get; set; } = new SolidColorBrush(Color.FromRgb(90, 160, 255));
        public Brush UpBrush { get; set; } = new SolidColorBrush(Color.FromRgb(74, 222, 128));
        public Brush GridBrush { get; set; } = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255));

        public SpeedChart()
        {
            SnapsToDevicePixels = true;
            ClipToBounds = true;
        }

        public void AddSample(double downKbps, double upKbps)
        {
            for (int i = Capacity - 1; i > 0; i--)
            {
                _down[i] = _down[i - 1];
                _up[i] = _up[i - 1];
            }
            _down[0] = downKbps;
            _up[0] = upKbps;
            _count = Math.Min(_count + 1, Capacity);

            double max = Math.Max(downKbps, upKbps);
            if (max > _peakKbps) _peakKbps = max;
            else _peakKbps *= 0.97; // slow decay so scale relaxes

            InvalidateVisual();
        }

        public void Reset()
        {
            Array.Clear(_down, 0, Capacity);
            Array.Clear(_up, 0, Capacity);
            _count = 0;
            _peakKbps = 1;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth;
            double h = ActualHeight;
            if (w <= 1 || h <= 1) return;

            // horizontal grid lines (25 / 50 / 75%)
            for (int i = 1; i < 4; i++)
            {
                double y = h - h * i / 4.0;
                dc.DrawLine(new Pen(GridBrush, 1), new Point(0, y), new Point(w, y));
            }

            if (_count < 2) return;

            double step = w / (Capacity - 1);
            double scale = h / _peakKbps * 0.92;

            DrawSeries(dc, _down, step, scale, h, DownBrush);
            DrawSeries(dc, _up, step, scale, h, UpBrush);
        }

        private void DrawSeries(DrawingContext dc, double[] data, double step, double scale, double h, Brush brush)
        {
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                bool started = false;
                for (int i = 0; i < _count; i++)
                {
                    double x = w_pt(i, step);
                    double y = h - data[i] * scale;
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
            dc.DrawGeometry(null, new Pen(brush, 1.4), geo);
        }

        private double w_pt(int i, double step)
        {
            return (Capacity - 1 - i) * step;
        }
    }
}