using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;

namespace YARG.Gameplay.HUD
{
    /// <summary>
    /// Per-hit timing feedback just above the strike line: ON TIME / EARLY n / LATE n (ms),
    /// MISS, EXTRA HIT, plus "avg n ms early/late" once recent hits lean one way, which is
    /// the cue to change the player's timing offset. Built in code on its track's HUD
    /// (shown for Remote Play players, <see cref="YARG.Player.YargPlayer.ShowHitTiming"/>).
    /// </summary>
    public class HitTimingDisplay : MonoBehaviour
    {
        /// <summary>Where on the highway (0 = strike line, 1 = far end).</summary>
        public const float TRACK_DEPTH = 0.13f;

        private const double ON_TIME_MS = 25;
        private const int AVERAGE_OF = 16;
        private const int AVERAGE_MIN = 10;
        private const double AVERAGE_SHOW_MS = 15;
        private const float HOLD_S = 0.35f;
        private const float FADE_S = 0.35f;

        private static readonly string ON_TIME = "#7CE38B";
        private static readonly string EARLY = "#6CC7FF";
        private static readonly string LATE = "#FFB347";
        private static readonly string BAD = "#FF6B6B";

        private TextMeshProUGUI _text;
        private CanvasGroup _group;
        private Sequence _anim;
        private readonly Queue<double> _recent = new();
        private double _recentSum;

        public static HitTimingDisplay Create(Transform parent, TMP_FontAsset font)
        {
            var go = new GameObject("Hit Timing", typeof(RectTransform), typeof(CanvasGroup));
            var rect = (RectTransform) go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(420f, 90f);

            var display = go.AddComponent<HitTimingDisplay>();
            display._group = go.GetComponent<CanvasGroup>();
            display._group.alpha = 0f;
            display._group.blocksRaycasts = false;
            display._group.interactable = false;

            var textGo = new GameObject("Text", typeof(RectTransform));
            var textRect = (RectTransform) textGo.transform;
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = textRect.offsetMax = Vector2.zero;

            var text = textGo.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.fontSize = 34f;
            text.fontStyle = FontStyles.Bold;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            text.outlineWidth = 0.2f;
            text.outlineColor = new Color32(0, 0, 0, 200);
            display._text = text;
            return display;
        }

        /// <param name="offsetMs">Hit time minus note time (negative = early).</param>
        public void ShowHit(double offsetMs)
        {
            _recent.Enqueue(offsetMs);
            _recentSum += offsetMs;
            while (_recent.Count > AVERAGE_OF) _recentSum -= _recent.Dequeue();

            int ms = (int) Math.Round(Math.Abs(offsetMs));
            string main = Math.Abs(offsetMs) <= ON_TIME_MS
                ? $"<color={ON_TIME}>ON TIME</color>"
                : offsetMs < 0
                    ? $"<color={EARLY}>EARLY {ms}</color>"
                    : $"<color={LATE}>LATE {ms}</color>";
            Show(main + AverageLine());
        }

        public void ShowMiss() => Show($"<color={BAD}>MISS</color>" + AverageLine());

        public void ShowExtraHit() => Show($"<color={BAD}>EXTRA HIT</color>" + AverageLine());

        public void ResetStats()
        {
            _recent.Clear();
            _recentSum = 0;
            _anim?.Kill();
            if (_group != null) _group.alpha = 0f;
        }

        private string AverageLine()
        {
            if (_recent.Count < AVERAGE_MIN) return "";

            double avg = _recentSum / _recent.Count;
            if (Math.Abs(avg) < AVERAGE_SHOW_MS) return "";

            return $"\n<size=55%><color=#FFFFFFCC>avg {Math.Round(Math.Abs(avg))} ms " +
                $"{(avg < 0 ? "early" : "late")}</color></size>";
        }

        private void Show(string richText)
        {
            _text.text = richText;
            _anim?.Kill();
            _group.alpha = 1f;
            transform.localScale = Vector3.one * 1.15f;
            _anim = DOTween.Sequence()
                .Append(transform.DOScale(1f, 0.08f).SetEase(Ease.OutCubic))
                .AppendInterval(HOLD_S)
                .Append(_group.DOFade(0f, FADE_S))
                .SetUpdate(true);
        }

        private void OnDestroy() => _anim?.Kill();
    }
}
