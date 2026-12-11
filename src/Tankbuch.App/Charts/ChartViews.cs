using Tankbuch.Core.Statistics;
using Font = Microsoft.Maui.Graphics.Font;

namespace Tankbuch.App.Charts;

/// <summary>Ein Datenpunkt: Datum (für die x-Position der Linie), Wert, Achsenbeschriftung und Text für die Wertanzeige.</summary>
public sealed record ChartPoint(DateTime Date, double Value, string AxisLabel, string ValueText);

/// <summary>Farben der Diagramme – hell/dunkel getrennt gewählt (und gegen die Kartenfarbe geprüft).</summary>
public readonly record struct ChartColors(Color Series, Color Grid, Color Muted, Color Text, Color Surface)
{
    public static ChartColors Current =>
        Application.Current?.RequestedTheme == AppTheme.Dark
            ? new(Color.FromArgb("#4A9FF0"), Color.FromArgb("#2E343B"), Color.FromArgb("#9AA4B2"), Color.FromArgb("#E8EAED"), Color.FromArgb("#1E2227"))
            : new(Color.FromArgb("#1565C0"), Color.FromArgb("#E6EAEF"), Color.FromArgb("#5F6B7A"), Color.FromArgb("#1B1F24"), Color.FromArgb("#FFFFFF"));
}

/// <summary>
/// Gemeinsame Basis: Datenbindung, Antippen zum Anzeigen eines Werts, Achsen und Wert-Hinweis.
/// Tippen auf einen Balken/Punkt zeigt dessen Wert, erneutes Tippen blendet ihn wieder aus.
/// </summary>
public abstract class ChartView : GraphicsView, IDrawable
{
    protected const float AxisFontSize = 11f;
    protected const float LabelFontSize = 12f;
    private const float TapSlop = 12f;

    private PointF _touchStart;
    private bool _isTap;

    public static readonly BindableProperty PointsProperty = BindableProperty.Create(
        nameof(Points), typeof(IReadOnlyList<ChartPoint>), typeof(ChartView), null,
        propertyChanged: (b, _, _) => ((ChartView)b).OnDataChanged());

    protected ChartView()
    {
        Drawable = this;
        HeightRequest = 200;
        BackgroundColor = Colors.Transparent;
        // Farben hängen vom Design ab – bei einem Wechsel (System oder Einstellung) neu zeichnen.
        Loaded += (_, _) =>
        {
            if (Application.Current is { } app)
            {
                app.RequestedThemeChanged += OnThemeChanged;
            }

            Invalidate();
        };
        Unloaded += (_, _) =>
        {
            if (Application.Current is { } app)
            {
                app.RequestedThemeChanged -= OnThemeChanged;
            }
        };
        // Nur ein echtes Antippen wählt aus – wer über das Diagramm scrollt, soll nichts auswählen.
        StartInteraction += (_, e) =>
        {
            _touchStart = e.Touches.FirstOrDefault();
            _isTap = true;
        };
        DragInteraction += (_, e) =>
        {
            var p = e.Touches.FirstOrDefault();
            if (Math.Abs(p.X - _touchStart.X) > TapSlop || Math.Abs(p.Y - _touchStart.Y) > TapSlop)
            {
                _isTap = false;
            }
        };
        CancelInteraction += (_, _) => _isTap = false;
        EndInteraction += (_, _) =>
        {
            if (_isTap)
            {
                Select(_touchStart);
            }

            _isTap = false;
        };
        if (Application.Current is { } app)
        {
            app.RequestedThemeChanged += (_, _) => Invalidate();
        }
    }

    public IReadOnlyList<ChartPoint>? Points
    {
        get => (IReadOnlyList<ChartPoint>?)GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    protected int SelectedIndex { get; private set; } = -1;

    protected IReadOnlyList<ChartPoint> Data => Points ?? [];

    /// <summary>x-Mittelpunkte der Datenpunkte aus dem letzten Zeichnen – für das Antippen.</summary>
    protected List<float> HitCenters { get; } = [];

    private void OnDataChanged()
    {
        SelectedIndex = -1;
        Invalidate();
    }

    private void Select(PointF touch)
    {
        if (HitCenters.Count == 0)
        {
            return;
        }

        var nearest = 0;
        for (var i = 1; i < HitCenters.Count; i++)
        {
            if (Math.Abs(HitCenters[i] - touch.X) < Math.Abs(HitCenters[nearest] - touch.X))
            {
                nearest = i;
            }
        }

        SelectedIndex = nearest == SelectedIndex ? -1 : nearest;
        Invalidate();
    }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        HitCenters.Clear();
        if (Data.Count == 0)
        {
            return;
        }

        DrawChart(canvas, dirtyRect, ChartColors.Current);
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e) => Invalidate();

    protected abstract void DrawChart(ICanvas canvas, RectF rect, ChartColors colors);

    /// <summary>Hairline-Gitter mit Werten links. Liefert die Breite der Beschriftung.</summary>
    protected static float DrawYAxis(ICanvas canvas, RectF plot, double min, double max, double step, ChartColors colors, Func<double, string> format)
    {
        canvas.StrokeColor = colors.Grid;
        canvas.StrokeSize = 1;
        canvas.StrokeDashPattern = null;
        canvas.FontColor = colors.Muted;
        canvas.FontSize = AxisFontSize;
        canvas.Font = Font.Default;

        for (var v = min; v <= max + step / 2; v += step)
        {
            var y = YFor(v, min, max, plot);
            canvas.DrawLine(plot.Left, y, plot.Right, y);
            canvas.DrawString(format(v), 0, y - 8, plot.Left - 6, 16, HorizontalAlignment.Right, VerticalAlignment.Center);
        }

        return plot.Left;
    }

    protected static float YFor(double value, double min, double max, RectF plot) =>
        (float)(plot.Bottom - (value - min) / (max - min) * plot.Height);

    /// <summary>Breite für die y-Achsenbeschriftung aus dem längsten Text.</summary>
    protected static float AxisWidth(ICanvas canvas, double min, double max, double step, Func<double, string> format)
    {
        float width = 0;
        for (var v = min; v <= max + step / 2; v += step)
        {
            width = Math.Max(width, canvas.GetStringSize(format(v), Font.Default, AxisFontSize).Width);
        }

        return width + 10;
    }

    /// <summary>Kleine Wertanzeige über einem Punkt, innerhalb des Diagramms gehalten.</summary>
    protected static void DrawCallout(ICanvas canvas, RectF bounds, float x, float y, string text, ChartColors colors)
    {
        var size = canvas.GetStringSize(text, Font.DefaultBold, LabelFontSize);
        var w = size.Width + 16;
        const float h = 24;
        var left = Math.Clamp(x - w / 2, bounds.Left, bounds.Right - w);
        var top = Math.Max(bounds.Top, y - h - 8);

        canvas.FillColor = colors.Surface;
        canvas.FillRoundedRectangle(left, top, w, h, 6);
        canvas.StrokeColor = colors.Grid;
        canvas.StrokeSize = 1;
        canvas.StrokeDashPattern = null;
        canvas.DrawRoundedRectangle(left, top, w, h, 6);

        canvas.Font = Font.DefaultBold;
        canvas.FontSize = LabelFontSize;
        canvas.FontColor = colors.Text;
        canvas.DrawString(text, left, top, w, h, HorizontalAlignment.Center, VerticalAlignment.Center);
    }

    /// <summary>Nachkommastellen passend zur Schrittweite der Achse.</summary>
    protected static Func<double, string> AxisFormat(double step)
    {
        var decimals = step >= 1 ? 0 : (int)Math.Ceiling(-Math.Log10(step));
        return v => v.ToString("N" + decimals, Services.Format.Culture);
    }
}

/// <summary>Säulendiagramm (z. B. Kosten pro Monat). Säulen ≤ 24 px, oben 4 px abgerundet, unten gerade.</summary>
public sealed class ColumnChartView : ChartView
{
    protected override void DrawChart(ICanvas canvas, RectF rect, ChartColors colors)
    {
        var data = Data;
        var maxValue = data.Max(p => p.Value);
        var (min, max, step) = maxValue > 0 ? NiceScale.For(0, maxValue) : (0, 1, 0.25);
        var format = AxisFormat(step);

        var axisWidth = AxisWidth(canvas, min, max, step, format);
        var plot = new RectF(axisWidth, 30, rect.Width - axisWidth - 4, rect.Height - 30 - 22);
        DrawYAxis(canvas, plot, min, max, step, colors, format);

        var slot = plot.Width / data.Count;
        var barWidth = Math.Min(24f, slot * 0.6f);
        var labelEvery = slot < 24 ? 2 : 1;
        var maxIndex = data.Select((p, i) => (p.Value, i)).MaxBy(t => t.Value).i;

        for (var i = 0; i < data.Count; i++)
        {
            var center = plot.Left + slot * (i + 0.5f);
            HitCenters.Add(center);

            var top = YFor(data[i].Value, min, max, plot);
            var height = plot.Bottom - top;
            if (height > 0.5f)
            {
                var dimmed = SelectedIndex >= 0 && SelectedIndex != i;
                canvas.FillColor = dimmed ? colors.Series.WithAlpha(0.35f) : colors.Series;
                var radius = Math.Min(4f, height);
                canvas.FillRoundedRectangle(center - barWidth / 2, top, barWidth, height, radius, radius, 0, 0);
            }

            // Bei engen Säulen nur jede zweite Beschriftung – vom Ende her, damit der jüngste Monat beschriftet ist.
            if ((data.Count - 1 - i) % labelEvery == 0)
            {
                canvas.Font = Font.Default;
                canvas.FontSize = AxisFontSize;
                canvas.FontColor = colors.Muted;
                canvas.DrawString(data[i].AxisLabel, center - slot, plot.Bottom + 4, slot * 2, 16, HorizontalAlignment.Center, VerticalAlignment.Top);
            }
        }

        // Ohne Auswahl wird nur der höchste Wert beschriftet, sonst der angetippte.
        var labelIndex = SelectedIndex >= 0 ? SelectedIndex : (maxValue > 0 ? maxIndex : -1);
        if (labelIndex >= 0)
        {
            DrawCallout(canvas, new RectF(0, 0, rect.Width, rect.Height), HitCenters[labelIndex],
                YFor(data[labelIndex].Value, min, max, plot), data[labelIndex].ValueText, colors);
        }
    }
}

/// <summary>Liniendiagramm über die Zeit (z. B. Verbrauch, Preis). 2 px Linie, optional Ø-Referenzlinie.</summary>
public sealed class LineChartView : ChartView
{
    public static readonly BindableProperty ReferenceValueProperty = BindableProperty.Create(
        nameof(ReferenceValue), typeof(double?), typeof(LineChartView), null,
        propertyChanged: (b, _, _) => ((LineChartView)b).Invalidate());

    public static readonly BindableProperty ReferenceTextProperty = BindableProperty.Create(
        nameof(ReferenceText), typeof(string), typeof(LineChartView), null,
        propertyChanged: (b, _, _) => ((LineChartView)b).Invalidate());

    /// <summary>Durchschnitt, als gestrichelte Linie mit Name und Zahl gezeichnet.</summary>
    public double? ReferenceValue
    {
        get => (double?)GetValue(ReferenceValueProperty);
        set => SetValue(ReferenceValueProperty, value);
    }

    public string? ReferenceText
    {
        get => (string?)GetValue(ReferenceTextProperty);
        set => SetValue(ReferenceTextProperty, value);
    }

    protected override void DrawChart(ICanvas canvas, RectF rect, ChartColors colors)
    {
        var data = Data;
        var (min, max, step) = NiceScale.For(data.Min(p => p.Value), data.Max(p => p.Value));
        var format = AxisFormat(step);

        var axisWidth = AxisWidth(canvas, min, max, step, format);
        var plot = new RectF(axisWidth, 30, rect.Width - axisWidth - 12, rect.Height - 30 - 22);
        DrawYAxis(canvas, plot, min, max, step, colors, format);

        // x nach Datum, damit Abstände zwischen Tankvorgängen ehrlich dargestellt werden.
        var first = data[0].Date;
        var spanDays = (data[^1].Date - first).TotalDays;
        float XFor(int i) => spanDays <= 0
            ? plot.Center.X
            : plot.Left + (float)((data[i].Date - first).TotalDays / spanDays) * plot.Width;

        var points = data.Select((p, i) => new PointF(XFor(i), YFor(p.Value, min, max, plot))).ToList();
        HitCenters.AddRange(points.Select(p => p.X));

        // Referenzlinie (Durchschnitt): über dem Gitter, unter der Datenlinie
        float? referenceY = null;
        if (ReferenceValue is { } reference && reference >= min && reference <= max)
        {
            var y = YFor(reference, min, max, plot);
            referenceY = y;
            canvas.StrokeColor = colors.Muted;
            canvas.StrokeSize = 1.5f;
            canvas.StrokeDashPattern = [6, 4];
            canvas.DrawLine(plot.Left, y, plot.Right, y);
            canvas.StrokeDashPattern = null;
        }

        // Linie
        canvas.StrokeColor = colors.Series;
        canvas.StrokeSize = 2;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.StrokeLineCap = LineCap.Round;
        if (points.Count > 1)
        {
            var path = new PathF(points[0]);
            foreach (var p in points.Skip(1))
            {
                path.LineTo(p);
            }

            canvas.DrawPath(path);
        }

        // Punkte (mit Ring in Kartenfarbe); bei vielen Punkten nur der letzte und der angetippte
        var showAll = points.Count <= 12;
        for (var i = 0; i < points.Count; i++)
        {
            if (showAll || i == points.Count - 1 || i == SelectedIndex)
            {
                DrawMarker(canvas, points[i], colors);
            }
        }

        // Name und Zahl der Referenzlinie – nach der Datenlinie, auf Kartenfarbe, damit sie lesbar bleiben
        if (referenceY is { } refY && !string.IsNullOrEmpty(ReferenceText))
        {
            var size = canvas.GetStringSize(ReferenceText, Font.Default, AxisFontSize);
            var box = new RectF(plot.Left + 2, refY - 9, size.Width + 8, 18);
            canvas.FillColor = colors.Surface;
            canvas.FillRoundedRectangle(box, 4);
            canvas.Font = Font.Default;
            canvas.FontSize = AxisFontSize;
            canvas.FontColor = colors.Muted;
            canvas.DrawString(ReferenceText, box, HorizontalAlignment.Center, VerticalAlignment.Center);
        }

        // x-Achse: erstes und letztes Datum
        canvas.Font = Font.Default;
        canvas.FontSize = AxisFontSize;
        canvas.FontColor = colors.Muted;
        canvas.DrawString(data[0].AxisLabel, plot.Left, plot.Bottom + 4, plot.Width / 2, 16, HorizontalAlignment.Left, VerticalAlignment.Top);
        if (data.Count > 1)
        {
            canvas.DrawString(data[^1].AxisLabel, plot.Center.X, plot.Bottom + 4, plot.Width / 2, 16, HorizontalAlignment.Right, VerticalAlignment.Top);
        }

        if (SelectedIndex >= 0)
        {
            // Fadenkreuz + Wert des angetippten Punkts
            var p = points[SelectedIndex];
            canvas.StrokeColor = colors.Muted;
            canvas.StrokeSize = 1;
            canvas.DrawLine(p.X, plot.Top, p.X, plot.Bottom);
            DrawMarker(canvas, p, colors);
            DrawCallout(canvas, new RectF(0, 0, rect.Width, rect.Height), p.X, p.Y,
                $"{data[SelectedIndex].AxisLabel}: {data[SelectedIndex].ValueText}", colors);
        }
        else
        {
            // Ohne Auswahl: jüngster Wert am Linienende
            DrawCallout(canvas, new RectF(0, 0, rect.Width, rect.Height), points[^1].X, points[^1].Y, data[^1].ValueText, colors);
        }
    }

    private static void DrawMarker(ICanvas canvas, PointF p, ChartColors colors)
    {
        canvas.FillColor = colors.Surface;
        canvas.FillCircle(p, 6);
        canvas.FillColor = colors.Series;
        canvas.FillCircle(p, 4);
    }
}
