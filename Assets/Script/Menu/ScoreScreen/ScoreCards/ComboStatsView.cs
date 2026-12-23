using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar;
using YARG.Gameplay.Scoring;
using YARG.Localization;
using YARG.Menu.QolKit;

namespace YARG.Menu.ScoreScreen
{
    /// <summary>
    /// Combo scoring's rows on a results card: how often each judgement was given and the combo, then (advanced) when
    /// the hits came and what the score is made of.
    /// </summary>
    public class ComboStatsView : MonoBehaviour
    {
        // The stock rows keep the same distance from the card's edges
        private const int INSET = 25;
        private const int TOP_PADDING = 4;
        private const float SPACING = 13f;

        private const float ROW_HEIGHT = 23f;
        private const float LABEL_SIZE = 20f;
        private const float VALUE_SIZE = 23f;
        private const float SMALL_VALUE_SIZE = 16.5f;

        // Room for the percentage after a count, so that the counts line up
        private const float PERCENT_WIDTH = 47f;

        private const float CHIP_SIZE = 12f;
        private const float CHIP_GAP = 10f;

        private const float SHARE_BAR_HEIGHT = 12f;
        private const float GAP = 2f;

        // Every bar of the graph stands for 5 ms. YARG's normal hit window reaches 70 ms to both sides
        private const int GRAPH_BARS = 28;
        private const float GRAPH_BAR_WIDTH = 11f;
        private const float GRAPH_BAR_MS = 5f;
        private const float GRAPH_REACH_MS = GRAPH_BARS / 2 * GRAPH_BAR_MS;
        private const float GRAPH_HEIGHT = 120f;
        private const float AXIS_HEIGHT = 20f;
        private const float AXIS_SIZE = 17f;

        private static readonly Color _lineColor = new(1f, 1f, 1f, 0.2f);

        private static readonly string[] _judgements = { "Perfect", "Early", "Late", "Miss" };
        private static readonly string[] _phraseResults = { "Awesome", "Strong", "GoodOrOkay", "MessyOrAwful" };

        private RectTransform _advanced;
        private RectTransform _advancedStart;

        /// <param name="content">The card's scrolling rows. These are put before all others.</param>
        /// <param name="isBand">Whether there was anyone to get a band bonus from.</param>
        public static ComboStatsView Create(RectTransform content, ComboScorer scorer, BaseStats stats, bool isBand)
        {
            var rows = CreateGroup("Combo Scoring", content, TOP_PADDING, INSET);
            rows.SetAsFirstSibling();

            var view = rows.gameObject.AddComponent<ComboStatsView>();
            CreateBasicRows(rows, scorer, stats);

            view._advanced = CreateGroup("Advanced", rows);
            view.CreateAdvancedRows(view._advanced, scorer, stats, isBand);
            view._advanced.gameObject.SetActive(false);

            return view;
        }

        public void SetAdvancedShown(bool isShown) => _advanced.gameObject.SetActive(isShown);

        /// <summary>How far below the top of the card's rows the advanced ones start.</summary>
        public float GetAdvancedTop()
        {
            var content = (RectTransform) transform.parent;
            var top = _advancedStart.TransformPoint(new Vector3(0f, _advancedStart.rect.yMax, 0f));
            return content.rect.yMax - content.InverseTransformPoint(top).y - SPACING;
        }

        private static void CreateBasicRows(Transform parent, ComboScorer scorer, BaseStats stats)
        {
            var counts = scorer.Counts;
            int total = counts.Sum();

            CreateShareBar(parent, counts);
            for (int i = 0; i < counts.Count; i++)
            {
                string label = scorer.IsVocals ? _phraseResults[i] : _judgements[i];
                CreateCountRow(parent, label, counts[i], total, ScoringStyle.ColorOf((Judgement) i));
            }

            CreateSeparator(parent);
            CreateRow(parent, "BestCombo", scorer.IsVocals ? FormatPhrases(stats.MaxCombo) : Format(stats.MaxCombo));
            CreateRow(parent, "AverageMultiplier", $"{scorer.AverageMultiplier:0.00}x");
            if (!scorer.IsVocals)
            {
                CreateRow(parent, stats is GuitarStats ? "Overstrums" : "Overhits", Format(scorer.ExtraPresses));
            }

            CreateRow(parent, "StarPower",
                stats.StarPowerActivationCount > 0 ? "+" + Format(scorer.StarPowerPoints) : Text("NotUsed"));
        }

        private void CreateAdvancedRows(Transform parent, ComboScorer scorer, BaseStats stats, bool isBand)
        {
            CreateSeparator(parent);

            if (scorer.Offsets.Count > 0)
            {
                _advancedStart = CreateTimingGraph(parent, scorer.Offsets);
                CreateRow(parent, "AverageTiming", FormatTiming(scorer.Offsets.Average()));
                CreateSeparator(parent);
            }

            var points = CreateRow(parent, scorer.IsVocals ? "PhrasePoints" : "NotePoints", Format(scorer.NotePoints));
            if (_advancedStart == null)
            {
                _advancedStart = points;
            }

            if (!scorer.IsVocals)
            {
                CreateRow(parent, "HeldNotes", Format(scorer.HeldPoints));
            }

            if (stats.MaxSoloBonusPoints > 0)
            {
                CreateRow(parent, "SoloBonus", Format(stats.SoloBonuses));
            }

            if (stats.CodaBonuses > 0)
            {
                CreateRow(parent, "EndingBonus", Format(stats.CodaBonuses));
            }

            string dim = ColorUtility.ToHtmlStringRGB(ScoringStyle.DimText);
            CreateRow(parent, "StarPowerPhrases", $"{Format(stats.StarPowerPhrasesHit)} " +
                $"<size={SMALL_VALUE_SIZE}><color=#{dim}>/ {Format(stats.TotalStarPowerPhrases)}</color></size>");

            if (isBand)
            {
                CreateRow(parent, "BandBonus", Format(scorer.BandBonus));
            }
        }

        private static string Text(string key) => Localize.Key("Menu.ScoreScreen.ComboScoring", key);

        private static string Format(int number) => number.ToString("N0");

        private static string FormatPhrases(int count) =>
            count == 1 ? Text("OnePhrase") : Localize.KeyFormat("Menu.ScoreScreen.ComboScoring.Phrases", count);

        private static string FormatTiming(float averageMs)
        {
            int ms = Mathf.RoundToInt(averageMs);
            return ms == 0
                ? Text("OnTime")
                : Localize.KeyFormat(
                    ms < 0 ? "Menu.ScoreScreen.ComboScoring.MsEarly" : "Menu.ScoreScreen.ComboScoring.MsLate",
                    Math.Abs(ms));
        }

        private static RectTransform CreateGroup(string name, Transform parent, int topPadding = 0, int inset = 0)
        {
            var group = QolLayout.Rect(name, parent);
            var layout = group.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(inset, inset, topPadding, 0);
            layout.spacing = SPACING;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;
            return group;
        }

        private static RectTransform CreateRow(Transform parent, string label, string value)
        {
            var row = QolLayout.Rect(label, parent);
            QolLayout.Layout(row, preferredHeight: ROW_HEIGHT);

            CreateLabel(row, label);
            ScoringStyle.CreateText("Value", row, ScoringStyle.Instance.SemiBold, VALUE_SIZE,
                TextAlignmentOptions.CaplineRight).text = value;
            return row;
        }

        private static void CreateCountRow(Transform parent, string label, int count, int total, Color color)
        {
            var row = QolLayout.Rect(label, parent);
            QolLayout.Layout(row, preferredHeight: ROW_HEIGHT);

            var chip = QolLayout.Rect("Chip", row).Anchor(0f, 0.5f, 0f, 0.5f);
            chip.sizeDelta = new Vector2(CHIP_SIZE, CHIP_SIZE);
            chip.anchoredPosition = new Vector2(CHIP_SIZE / 2f, 0f);
            CreateImage(chip, color, ScoringStyle.Instance.Rounded).pixelsPerUnitMultiplier = 2.4f;

            CreateLabel(row, label).rectTransform.Fill(left: CHIP_SIZE + CHIP_GAP);

            var value = ScoringStyle.CreateText("Value", row, ScoringStyle.Instance.SemiBold, VALUE_SIZE,
                TextAlignmentOptions.CaplineRight);
            value.rectTransform.Fill(right: PERCENT_WIDTH);
            value.text = Format(count);

            // 0% and 100% are only shown when they are exact
            int percent = count == total || count == 0
                ? count == 0 ? 0 : 100
                : Mathf.Clamp(Mathf.RoundToInt(100f * count / total), 1, 99);
            var share = ScoringStyle.CreateText("Share", row, ScoringStyle.Instance.Medium, SMALL_VALUE_SIZE,
                TextAlignmentOptions.CaplineRight);
            share.color = ScoringStyle.DimText;
            share.text = $"{percent}%";
        }

        private static TextMeshProUGUI CreateLabel(Transform row, string label)
        {
            var text = ScoringStyle.CreateText("Label", row, ScoringStyle.Instance.Medium, LABEL_SIZE,
                TextAlignmentOptions.CaplineLeft);
            text.fontStyle = FontStyles.UpperCase;
            text.color = ScoringStyle.DimText;
            text.text = Text(label);
            return text;
        }

        private static Image CreateImage(RectTransform rect, Color color, Sprite sprite = null)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            if (sprite != null)
            {
                image.sprite = sprite;
                image.type = Image.Type.Sliced;
            }

            return image;
        }

        private static void CreateSeparator(Transform parent)
        {
            var line = QolLayout.Rect("Separator", parent);
            QolLayout.Layout(line, preferredHeight: 1f);
            CreateImage(line, _lineColor);
        }

        /// <summary>One bar split into the four judgements, with rounded ends.</summary>
        private static void CreateShareBar(Transform parent, IReadOnlyList<int> counts)
        {
            var bar = QolLayout.Rect("Shares", parent);
            QolLayout.Layout(bar, preferredHeight: SHARE_BAR_HEIGHT);

            int total = counts.Sum();
            if (total == 0)
            {
                CreateImage(bar, _lineColor, ScoringStyle.Instance.Rounded);
                return;
            }

            int before = 0;
            for (int i = 0; i < counts.Count; i++)
            {
                if (counts[i] == 0)
                {
                    continue;
                }

                bool isFirst = before == 0;
                float from = before / (float) total;
                before += counts[i];
                bool isLast = before == total;

                var part = QolLayout.Rect(_judgements[i], bar).Anchor(from, 0f, before / (float) total, 1f);
                part.offsetMin = new Vector2(isFirst ? 0f : GAP / 2f, 0f);
                part.offsetMax = new Vector2(isLast ? 0f : -GAP / 2f, 0f);

                var style = ScoringStyle.Instance;
                CreateImage(part, ScoringStyle.ColorOf((Judgement) i),
                    isFirst && isLast ? style.Rounded : isFirst || isLast ? style.RoundedLeft : null);
                if (isLast && !isFirst)
                {
                    part.localScale = new Vector3(-1f, 1f, 1f);
                }
            }
        }

        /// <summary>How many hits were how early or late, in the colours of their judgement.</summary>
        private static RectTransform CreateTimingGraph(Transform parent, IReadOnlyList<float> offsets)
        {
            var counts = new int[GRAPH_BARS];
            foreach (float offset in offsets)
            {
                counts[Mathf.Clamp(Mathf.FloorToInt((offset + GRAPH_REACH_MS) / GRAPH_BAR_MS), 0, GRAPH_BARS - 1)]++;
            }

            var graph = QolLayout.Rect("Timing", parent);
            QolLayout.Layout(graph, preferredHeight: GRAPH_HEIGHT + AXIS_HEIGHT);

            var plot = QolLayout.Rect("Plot", graph).Anchor(0.5f, 1f, 0.5f, 1f);
            plot.pivot = new Vector2(0.5f, 1f);
            plot.sizeDelta = new Vector2(GRAPH_BARS * (GRAPH_BAR_WIDTH + GAP) - GAP, GRAPH_HEIGHT);

            float highest = counts.Max();
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] == 0)
                {
                    continue;
                }

                float middle = (i + 0.5f) * GRAPH_BAR_MS - GRAPH_REACH_MS;
                var judgement = Math.Abs(middle) <= ComboScorer.PERFECT_WINDOW * 1000 ? Judgement.Perfect
                    : middle < 0 ? Judgement.Early : Judgement.Late;

                var bar = QolLayout.Rect($"{middle} ms", plot).BottomLeft(i * (GRAPH_BAR_WIDTH + GAP), 0f,
                    GRAPH_BAR_WIDTH, Mathf.Max(1f, Mathf.Round(GRAPH_HEIGHT * counts[i] / highest)));
                CreateImage(bar, ScoringStyle.ColorOf(judgement));
            }

            CreateImage(QolLayout.Rect("Axis", plot).BottomStrip(-1f, 1f), _lineColor);

            var onTime = QolLayout.Rect("On Time", plot).Anchor(0.5f, 0f, 0.5f, 1f);
            onTime.sizeDelta = new Vector2(1f, 0f);
            CreateImage(onTime, new Color(1f, 1f, 1f, 0.35f));

            CreateAxisLabel(plot, "MsEarly", TextAlignmentOptions.BottomLeft);
            CreateAxisLabel(plot, "MsLate", TextAlignmentOptions.BottomRight);
            return graph;
        }

        private static void CreateAxisLabel(Transform plot, string key, TextAlignmentOptions alignment)
        {
            var label = ScoringStyle.CreateText(key, plot, ScoringStyle.Instance.Medium, AXIS_SIZE, alignment);
            label.rectTransform.BottomStrip(-AXIS_HEIGHT - 2f, AXIS_HEIGHT);
            label.color = ScoringStyle.DimText;
            label.text = Localize.KeyFormat($"Menu.ScoreScreen.ComboScoring.{key}", (int) GRAPH_REACH_MS);
        }
    }
}
