using System;
using DG.Tweening;
using TMPro;
using UnityEngine;

namespace YARG.Gameplay.HUD
{
    /// <summary>
    /// Hit quality under the strike line, Festival style: PERFECT / EARLY / LATE for hits (one
    /// colour each), and TOO EARLY / TOO LATE / MISS in red for misses. Each message replaces
    /// the last and disappears 4 s after it appeared. Hits also show the combo they built.
    /// Built in code on its track's HUD; the "Show Hit Timing" setting turns it off.
    /// </summary>
    public class HitTimingDisplay : MonoBehaviour
    {
        /// <summary>How far below the strike line, as a share of the screen height.</summary>
        public const float BELOW_STRIKE_LINE = 0.055f;

        private const double PERFECT_MS = 25;
        private const int MIN_COMBO = 2;
        private const float SHOW_S = 4f;
        private const float FADE_S = 0.3f;

        private static readonly Color PERFECT = new Color32(0xFF, 0xD5, 0x4A, 0xFF);   // gold
        private static readonly Color EARLY = new Color32(0x5C, 0xC8, 0xFF, 0xFF);     // blue
        private static readonly Color LATE = new Color32(0xFF, 0x7A, 0x45, 0xFF);      // orange
        private static readonly Color MISSED = new Color32(0xFF, 0x4D, 0x4D, 0xFF);    // red

        private TextMeshProUGUI _text;
        private CanvasGroup _group;
        private Sequence _anim;
        private Tween _pendingMiss;

        public static HitTimingDisplay Create(Transform parent, TMP_FontAsset font)
        {
            var go = new GameObject("Hit Timing", typeof(RectTransform), typeof(CanvasGroup));
            var rect = (RectTransform) go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = new Vector2(480f, 50f);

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
            text.fontSize = 32f;
            text.fontStyle = FontStyles.Bold | FontStyles.Italic;
            text.characterSpacing = 4f;
            text.alignment = TextAlignmentOptions.Center;
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            text.outlineWidth = 0.2f;
            text.outlineColor = new Color32(0, 0, 0, 200);
            display._text = text;
            return display;
        }

        /// <param name="offsetMs">Hit time minus note time (negative = early).</param>
        /// <param name="combo">Notes hit in a row, this one included.</param>
        public void ShowHit(double offsetMs, int combo)
        {
            string count = combo >= MIN_COMBO ? $"  <size=80%><color=#FFFFFF>{combo} COMBO</color></size>" : "";

            if (Math.Abs(offsetMs) <= PERFECT_MS)
            {
                Show("PERFECT" + count, PERFECT);
            }
            else if (offsetMs < 0)
            {
                Show("EARLY" + count, EARLY);
            }
            else
            {
                Show("LATE" + count, LATE);
            }
        }

        /// <summary>A stray press shortly before a note's window opened (the note is then missed).</summary>
        public void ShowTooEarly() => Show("TOO EARLY", MISSED);

        /// <summary>A stray press shortly after a missed note's window closed.</summary>
        public void ShowTooLate() => Show("TOO LATE", MISSED);

        /// <summary>
        /// A missed note with no stray press before it: shows MISS after <paramref name="delayS"/>
        /// unless a late press (<see cref="ShowTooLate"/>) or a hit replaces it first.
        /// </summary>
        public void ShowMissSoon(float delayS)
        {
            _pendingMiss?.Kill();
            _pendingMiss = DOVirtual.DelayedCall(delayS, () => Show("MISS", MISSED), ignoreTimeScale: true);
        }

        public void Hide()
        {
            _pendingMiss?.Kill();
            _anim?.Kill();
            if (_group != null) _group.alpha = 0f;
        }

        private void Show(string label, Color color)
        {
            _pendingMiss?.Kill();
            _text.text = label;
            _text.color = color;
            _anim?.Kill();
            _group.alpha = 1f;
            transform.localScale = Vector3.one * 1.12f;
            _anim = DOTween.Sequence()
                .Append(transform.DOScale(1f, 0.08f).SetEase(Ease.OutCubic))
                .AppendInterval(SHOW_S - 0.08f - FADE_S)
                .Append(_group.DOFade(0f, FADE_S))
                .SetUpdate(true);
        }

        private void OnDestroy()
        {
            _pendingMiss?.Kill();
            _anim?.Kill();
        }
    }
}
