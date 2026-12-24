using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace CivSim.Viewer
{
    /// <summary>
    /// A small line chart drawn with Painter2D: x is the sample index (labelled with years), y runs from 0 to a rounded
    /// maximum, with axes, three grid lines, tick labels, a legend and a hover readout (a vertical cursor and the values
    /// at the nearest sample). In strip mode it draws one coloured band per sample instead (e.g. majority belief).
    /// NaN values are gaps. Labels are child Labels, so the chart needs no font of its own.
    /// </summary>
    public sealed class LineChart : VisualElement
    {
        public sealed class Line
        {
            public string Name;
            public Color Color;
            public Func<int, float> Value;
        }

        const float Left = 46, Right = 8, Top = 18, Bottom = 16;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static Color AxisColor { get { return Skins.Palette.ChartAxis; } }
        static Color GridColor { get { return Skins.Palette.ChartGrid; } }
        static Color CursorColor { get { return Skins.Palette.ChartCursor; } }

        readonly Label titleLabel, readoutLabel, yMaxLabel, yMidLabel, yMinLabel, xMinLabel, xMaxLabel;
        readonly List<Line> lines = new List<Line>();
        int count;
        Func<int, int> yearOf = i => i;
        Func<int, Color> stripColor;
        Func<int, string> stripText;
        string unit = "";
        float yMax = 1;
        int hover = -1;

        /// <summary>The readout and the legend live outside the plot (the owner adds them below it).</summary>
        public Label ReadoutLabel { get { return readoutLabel; } }
        public VisualElement Legend { get; private set; }
        public string Title { get { return titleLabel.text; } }
        public int SampleCount { get { return count; } }
        public int HoverIndex { get { return hover; } }
        public float YMax { get { return yMax; } }
        public IReadOnlyList<Line> Lines { get { return lines; } }
        public bool IsStrip { get { return stripColor != null; } }
        /// <summary>What the readout shows: the hovered sample, or the latest one.</summary>
        public string ReadoutText { get { return readoutLabel.text; } }

        public LineChart(string title)
        {
            AddToClassList("history-chart");
            titleLabel = Child("history-chart-title", title);
            readoutLabel = new Label("") { pickingMode = PickingMode.Ignore };
            readoutLabel.AddToClassList("history-chart-readout");
            Legend = new VisualElement { pickingMode = PickingMode.Ignore };
            Legend.AddToClassList("history-legend");
            yMaxLabel = Child("history-chart-tick", "");
            yMidLabel = Child("history-chart-tick", "");
            yMinLabel = Child("history-chart-tick", "0");
            xMinLabel = Child("history-chart-tick", "");
            xMaxLabel = Child("history-chart-tick", "");
            generateVisualContent += ctx => Draw(ctx.painter2D, contentRect.width, contentRect.height);
            RegisterCallback<GeometryChangedEvent>(_ => PlaceLabels());
            RegisterCallback<PointerMoveEvent>(e => HoverAtX(e.localPosition.x));
            RegisterCallback<PointerLeaveEvent>(_ => SetHover(-1));
        }

        Label Child(string cls, string text)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            Add(l);
            return l;
        }

        /// <summary>Show lines over count samples; year(i) labels sample i; unit follows values in the readout.</summary>
        public void SetLines(int count, Func<int, int> year, IEnumerable<Line> newLines, string unit = "")
        {
            this.count = count;
            yearOf = year;
            this.unit = unit;
            stripColor = null; stripText = null;
            lines.Clear();
            lines.AddRange(newLines);
            float max = 0;
            foreach (var l in lines)
                for (int i = 0; i < count; i++) { float v = l.Value(i); if (!float.IsNaN(v) && v > max) max = v; }
            yMax = NiceMax(max);
            Changed();
        }

        /// <summary>Strip mode: one band per sample in colour(i); text(i) for the readout.</summary>
        public void SetStrip(int count, Func<int, int> year, Func<int, Color> colour, Func<int, string> text)
        {
            this.count = count;
            yearOf = year;
            lines.Clear();
            stripColor = colour; stripText = text;
            yMax = 1;
            Changed();
        }

        void Changed()
        {
            if (hover >= count) hover = -1;
            if (stripColor != null) { yMaxLabel.text = yMidLabel.text = yMinLabel.text = ""; }
            else { yMaxLabel.text = Short(yMax); yMidLabel.text = Short(yMax / 2); yMinLabel.text = "0"; }
            xMinLabel.text = count > 0 ? "Y" + yearOf(0) : "";
            xMaxLabel.text = count > 1 ? "Y" + yearOf(count - 1) : "";
            readoutLabel.text = Readout(hover >= 0 ? hover : count - 1);
            Legend.Clear();
            foreach (var l in lines)
            {
                var item = new VisualElement { pickingMode = PickingMode.Ignore };
                item.AddToClassList("faith-legend-item");
                var sw = new VisualElement { pickingMode = PickingMode.Ignore };
                sw.AddToClassList("faith-swatch");
                sw.style.backgroundColor = l.Color;
                var t = new Label(l.Name) { pickingMode = PickingMode.Ignore };
                t.AddToClassList("legend-label");
                item.Add(sw); item.Add(t);
                Legend.Add(item);
            }
            PlaceLabels();
            MarkDirtyRepaint();
        }

        /// <summary>The readout for sample i: year, then each line's value (or the strip's text).</summary>
        public string Readout(int i)
        {
            if (i < 0 || i >= count) return count == 0 ? "no data yet" : "";
            var sb = new StringBuilder("Y").Append(yearOf(i)).Append(": ");
            if (stripText != null) return sb.Append(stripText(i)).ToString();
            for (int k = 0; k < lines.Count; k++)
            {
                float v = lines[k].Value(i);
                if (k > 0) sb.Append(", ");
                sb.Append(lines[k].Name).Append(' ').Append(float.IsNaN(v) ? "-" : Value(v)).Append(unit);
            }
            return sb.ToString();
        }

        /// <summary>Hover at a local x position (the pointer handler; the check calls it too).</summary>
        public void HoverAtX(float x)
        {
            float w = contentRect.width;
            if (count == 0 || float.IsNaN(w) || w <= Left + Right) { SetHover(-1); return; }
            SetHover(IndexAtFraction((x - Left) / (w - Left - Right)));
        }

        /// <summary>The sample nearest a fraction (0..1) of the plot's width.</summary>
        public int IndexAtFraction(float f)
        {
            if (count == 0) return -1;
            if (f < -0.02f || f > 1.02f) return -1;
            return Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(f) * (count - 1)), 0, count - 1);
        }

        public void SetHover(int i)
        {
            if (i >= count) i = -1;
            if (i == hover) return;
            hover = i;
            readoutLabel.text = Readout(hover >= 0 ? hover : count - 1);
            MarkDirtyRepaint();
        }

        void PlaceLabels()
        {
            float w = contentRect.width, h = contentRect.height;
            if (float.IsNaN(w) || w <= 0 || h <= 0) return;
            float top = Top, bottom = h - Bottom;
            Place(yMaxLabel, 0, top - 7, Left - 4);
            Place(yMidLabel, 0, (top + bottom) / 2 - 7, Left - 4);
            Place(yMinLabel, 0, bottom - 7, Left - 4);
            Place(xMinLabel, Left, bottom + 1, -1);
            xMaxLabel.style.left = StyleKeyword.Auto;
            xMaxLabel.style.right = Right;
            xMaxLabel.style.top = bottom + 1;
        }

        static void Place(Label l, float x, float y, float width)
        {
            l.style.left = x; l.style.top = y;
            if (width > 0) { l.style.width = width; l.style.unityTextAlign = TextAnchor.UpperRight; }
        }

        /// <summary>
        /// Draw the chart into a painter at a size. Public and free of panel state, so the viewer check can render it
        /// into an offscreen Painter2D.
        /// </summary>
        public void Draw(Painter2D p, float width, float height)
        {
            if (float.IsNaN(width) || width <= Left + Right + 4 || height <= Top + Bottom + 4) return;
            float x0 = Left, x1 = width - Right, y0 = Top, y1 = height - Bottom;

            // Grid and axes.
            p.lineWidth = 1;
            p.strokeColor = GridColor;
            for (int g = 0; g < 2; g++)
            {
                float y = y0 + (y1 - y0) * g / 2f;
                p.BeginPath(); p.MoveTo(new Vector2(x0, y)); p.LineTo(new Vector2(x1, y)); p.Stroke();
            }
            p.strokeColor = AxisColor;
            p.BeginPath(); p.MoveTo(new Vector2(x0, y0)); p.LineTo(new Vector2(x0, y1)); p.LineTo(new Vector2(x1, y1)); p.Stroke();

            if (count > 0)
            {
                float dx = count > 1 ? (x1 - x0) / (count - 1) : 0;
                if (stripColor != null)
                {
                    float band = count > 1 ? (x1 - x0) / count : x1 - x0;
                    for (int i = 0; i < count; i++)
                    {
                        float a = x0 + band * i, b = a + band + 0.5f;
                        p.fillColor = stripColor(i);
                        p.BeginPath();
                        p.MoveTo(new Vector2(a, y0 + 2)); p.LineTo(new Vector2(b, y0 + 2)); p.LineTo(new Vector2(b, y1 - 1)); p.LineTo(new Vector2(a, y1 - 1));
                        p.ClosePath();
                        p.Fill();
                    }
                }
                else
                {
                    p.lineWidth = 1.5f;
                    p.lineJoin = LineJoin.Round;
                    foreach (var l in lines)
                    {
                        p.strokeColor = l.Color;
                        bool open = false;
                        int points = 0;
                        p.BeginPath();
                        for (int i = 0; i < count; i++)
                        {
                            float v = l.Value(i);
                            if (float.IsNaN(v)) { open = false; continue; }
                            var pt = new Vector2(count > 1 ? x0 + dx * i : (x0 + x1) / 2, y1 - (y1 - y0) * Mathf.Clamp01(v / yMax));
                            if (!open) { p.MoveTo(pt); open = true; } else p.LineTo(pt);
                            points++;
                        }
                        if (points > 0) p.Stroke();
                    }
                }
                if (hover >= 0 && hover < count)
                {
                    float x = count > 1 ? x0 + dx * hover : (x0 + x1) / 2;
                    if (stripColor != null) x = x0 + (x1 - x0) * (hover + 0.5f) / count;
                    p.lineWidth = 1;
                    p.strokeColor = CursorColor;
                    p.BeginPath(); p.MoveTo(new Vector2(x, y0)); p.LineTo(new Vector2(x, y1)); p.Stroke();
                }
            }
        }

        /// <summary>A round axis maximum at or above v: 1, 2 or 5 times a power of ten.</summary>
        public static float NiceMax(float v)
        {
            if (v <= 0 || float.IsNaN(v)) return 1;
            float pow = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(v)));
            foreach (float m in new[] { 1f, 2f, 5f, 10f }) if (v <= m * pow * 1.0001f) return m * pow;
            return 10 * pow;
        }

        static string Short(float v)
        {
            if (v >= 1e6f) return (v / 1e6f).ToString("0.#", Inv) + "M";
            if (v >= 1e3f) return (v / 1e3f).ToString("0.#", Inv) + "k";
            return v.ToString(v < 10 && v != Mathf.Round(v) ? "0.##" : "0", Inv);
        }

        static string Value(float v)
        {
            return v == Mathf.Round(v) && Math.Abs(v) < 1e9 ? ((long)v).ToString("N0", Inv) : v.ToString("0.00", Inv);
        }
    }
}
