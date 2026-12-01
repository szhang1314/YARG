using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Menu.QolKit;

namespace YARG.Menu.Profiles
{
    /// <summary>One line of a <see cref="LineChart"/>: y values 0–1 at x = 0, 1, 2… (one point per play/attempt).</summary>
    public sealed class LineSeries
    {
        public readonly List<float> Values = new();
        /// <summary>Set by the caller from <see cref="QolColors"/> (skin-aware).</summary>
        public Color Color = Color.white;
        public float Width = 3f;
        public bool ShowPoints = true;
    }

    /// <summary>
    /// Draws grid lines and line series in its rect (QoL profiles' performance and improvement graphs).
    /// A plain <see cref="MaskableGraphic"/>: no textures, no packages. Labels are added by <see cref="LineChart"/>.
    /// </summary>
    public sealed class LineChartGraphic : MaskableGraphic
    {
        public readonly List<LineSeries> Series = new();
        public int   PointCount;
        public int   GridLines = 4;
        /// <summary>Faint main text colour (MenuData.Colors via <see cref="QolColors"/>).</summary>
        public Color GridColor = QolColors.Faint();

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r = GetPixelAdjustedRect();

            for (int i = 0; i <= GridLines; i++)
            {
                float y = r.yMin + r.height * i / GridLines;
                AddSegment(vh, new Vector2(r.xMin, y), new Vector2(r.xMax, y), 1.5f, GridColor);
            }

            if (PointCount <= 0) return;

            foreach (var series in Series)
            {
                Vector2? previous = null;
                for (int i = 0; i < series.Values.Count; i++)
                {
                    float v = series.Values[i];
                    if (float.IsNaN(v))
                    {
                        previous = null;
                        continue;
                    }

                    var p = new Vector2(XFor(r, i), r.yMin + r.height * Mathf.Clamp01(v));
                    if (previous.HasValue) AddSegment(vh, previous.Value, p, series.Width, series.Color);
                    if (series.ShowPoints) AddSquare(vh, p, series.Width * 1.8f, series.Color);
                    previous = p;
                }
            }
        }

        private float XFor(Rect r, int index) =>
            PointCount <= 1 ? r.center.x : r.xMin + r.width * index / (PointCount - 1);

        private static void AddSegment(VertexHelper vh, Vector2 a, Vector2 b, float width, Color32 color)
        {
            var dir = b - a;
            if (dir.sqrMagnitude < 0.0001f) return;
            var n = new Vector2(-dir.y, dir.x).normalized * (width / 2f);
            AddQuad(vh, a - n, a + n, b + n, b - n, color);
        }

        private static void AddSquare(VertexHelper vh, Vector2 c, float size, Color32 color)
        {
            float h = size / 2f;
            AddQuad(vh, c + new Vector2(-h, -h), c + new Vector2(-h, h), c + new Vector2(h, h), c + new Vector2(h, -h),
                color);
        }

        private static void AddQuad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
        {
            int start = vh.currentVertCount;
            vh.AddVert(a, color, Vector2.zero);
            vh.AddVert(b, color, Vector2.zero);
            vh.AddVert(c, color, Vector2.zero);
            vh.AddVert(d, color, Vector2.zero);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start + 2, start + 3, start);
        }
    }

    /// <summary>
    /// A line chart with percentage y-axis labels, x-axis captions and an empty-state message. The lines are
    /// drawn by <see cref="LineChartGraphic"/>; labels use the QoL kit's caption style and the grid its faint
    /// colour, so fonts and colours match the stock menus (and the menu skin).
    /// </summary>
    public sealed class LineChart
    {
        /// <summary>Axis labels are smaller than the stock caption so they fit beside the plot.</summary>
        private const float LABEL_SIZE = 18f;

        public readonly RectTransform Root;
        private readonly LineChartGraphic _graphic;
        private readonly TextMeshProUGUI _xStart;
        private readonly TextMeshProUGUI _xEnd;
        private readonly TextMeshProUGUI _empty;

        public LineChart(Transform parent)
        {
            Root = QolLayout.Rect("Line Chart", parent);
            var plot = QolLayout.Rect("Plot", Root).Fill(70, 14, 14, 40);
            _graphic = plot.gameObject.AddComponent<LineChartGraphic>();
            _graphic.raycastTarget = false;
            _graphic.GridColor = QolColors.Faint();

            for (int i = 0; i <= _graphic.GridLines; i++)
            {
                var label = QolText.Create("Y " + i, Root, QolTextStyle.Caption, TextAlignmentOptions.MidlineRight,
                    LABEL_SIZE);
                var rect = label.rectTransform;
                float t = (float) i / _graphic.GridLines;
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 0f);
                rect.pivot = new Vector2(0f, 0.5f);
                rect.sizeDelta = new Vector2(62f, 24f);
                // Placed along the plot's height (40 px bottom inset, 14 px top inset)
                label.gameObject.AddComponent<ChartLabelAnchor>().Init(plot, t);
                label.text = Mathf.RoundToInt(t * 100) + "%";
            }

            _xStart = QolText.Create("X Start", Root, QolTextStyle.Caption, size: LABEL_SIZE);
            _xStart.rectTransform.anchorMin = _xStart.rectTransform.anchorMax = Vector2.zero;
            _xStart.rectTransform.pivot = Vector2.zero;
            _xStart.rectTransform.anchoredPosition = new Vector2(70f, 4f);
            _xStart.rectTransform.sizeDelta = new Vector2(400f, 30f);

            _xEnd = QolText.Create("X End", Root, QolTextStyle.Caption, TextAlignmentOptions.MidlineRight, LABEL_SIZE);
            _xEnd.rectTransform.anchorMin = _xEnd.rectTransform.anchorMax = new Vector2(1f, 0f);
            _xEnd.rectTransform.pivot = new Vector2(1f, 0f);
            _xEnd.rectTransform.anchoredPosition = new Vector2(-14f, 4f);
            _xEnd.rectTransform.sizeDelta = new Vector2(400f, 30f);

            _empty = QolText.Create("Empty", plot, QolTextStyle.Caption, TextAlignmentOptions.Center);
            _empty.rectTransform.Fill();
        }

        /// <param name="emptyText">Shown instead of the lines when there is nothing to draw.</param>
        public void SetData(IEnumerable<LineSeries> series, int pointCount, string xStart, string xEnd,
            string emptyText)
        {
            _graphic.Series.Clear();
            _graphic.Series.AddRange(series);
            _graphic.PointCount = pointCount;
            _graphic.SetVerticesDirty();

            _xStart.text = pointCount > 0 ? xStart : string.Empty;
            _xEnd.text = pointCount > 1 ? xEnd : string.Empty;
            _empty.text = pointCount > 0 ? string.Empty : emptyText;
        }
    }

    /// <summary>Keeps a y-axis label beside a fraction of the plot's height when the layout changes.</summary>
    internal sealed class ChartLabelAnchor : MonoBehaviour
    {
        private RectTransform _plot;
        private float _fraction;

        public void Init(RectTransform plot, float fraction)
        {
            _plot = plot;
            _fraction = fraction;
        }

        private void LateUpdate()
        {
            if (_plot == null) return;
            var rect = (RectTransform) transform;
            var parent = (RectTransform) rect.parent;
            // Plot bottom-left in the parent's space, then up by the fraction of its height
            var plotRect = _plot.rect;
            Vector2 bottom = parent.InverseTransformPoint(_plot.TransformPoint(new Vector2(plotRect.xMin, plotRect.yMin)));
            float y = bottom.y + plotRect.height * _fraction - parent.rect.yMin;
            rect.anchoredPosition = new Vector2(0f, y);
        }
    }
}
