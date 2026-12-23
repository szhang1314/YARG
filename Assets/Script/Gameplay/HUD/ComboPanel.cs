using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Gameplay.Scoring;
using YARG.Localization;
using YARG.Menu.QolKit;

namespace YARG.Gameplay.HUD
{
    /// <summary>
    /// Combo scoring's panel: the combo, the multiplier it has built and the percentage so far. It takes the place of
    /// YARG's round multiplier badge.
    /// </summary>
    public class ComboPanel : MonoBehaviour
    {
        public const float WIDTH = 500f;
        public const float HEIGHT = 70f;

        private const float BORDER = 3f;
        private const float PADDING = 20f;

        // The bar takes up the bottom of the panel, so the texts sit a little above the middle
        private const float TEXT_RISE = 4f;

        private const float TEXT_SIZE = 28f;
        private const float MULTIPLIER_SIZE = 47f;

        // Beside the widest multiplier
        private const float STAR_POWER_TAG_X = 73f;
        private const float STAR_POWER_TAG_SIZE = 27f;

        private Image           _background;
        private Image           _bar;
        private TextMeshProUGUI _combo;
        private TextMeshProUGUI _multiplier;
        private TextMeshProUGUI _percent;
        private GameObject      _starPowerTag;

        private string _comboFormat;
        private string _flawlessComboFormat;

        private (int Combo, bool IsGold)               _shownCombo = (-1, false);
        private int                                    _shownMultiplier = -1;
        private int                                    _shownPercent = -1;
        private (bool IsFull, bool IsStarPowerActive)? _shownLook;

        /// <param name="comboLabel">Localization key of the words after the number, such as "combo".</param>
        public static ComboPanel Create(Transform parent, string comboLabel)
        {
            var style = ScoringStyle.Instance;

            var rect = QolLayout.Rect("Combo Panel", parent);
            rect.sizeDelta = new Vector2(WIDTH, HEIGHT);

            var panel = rect.gameObject.AddComponent<ComboPanel>();
            panel._background = rect.gameObject.AddComponent<Image>();
            panel._background.raycastTarget = false;

            panel._bar = QolLayout.Rect("Bar", rect).Fill().gameObject.AddComponent<Image>();
            panel._bar.sprite = style.PanelBar;
            panel._bar.type = Image.Type.Filled;
            panel._bar.fillMethod = Image.FillMethod.Horizontal;
            panel._bar.raycastTarget = false;

            TextMeshProUGUI CreateText(string name, TMP_FontAsset font, float size, TextAlignmentOptions alignment)
            {
                var text = ScoringStyle.CreateText(name, rect, font, size, alignment);
                text.rectTransform.Fill(left: BORDER + PADDING, right: BORDER + PADDING, bottom: 2f * TEXT_RISE);
                return text;
            }

            panel._combo = CreateText("Combo", style.SemiBold, TEXT_SIZE, TextAlignmentOptions.CaplineLeft);
            panel._multiplier = CreateText("Multiplier", style.Bold, MULTIPLIER_SIZE, TextAlignmentOptions.Capline);
            panel._percent = CreateText("Percent", style.SemiBold, TEXT_SIZE, TextAlignmentOptions.CaplineRight);

            var tag = QolLayout.Rect("Star Power", rect);
            tag.sizeDelta = new Vector2(40f, 28f);
            tag.anchoredPosition = new Vector2(STAR_POWER_TAG_X, TEXT_RISE + 1f);
            var tagBackground = tag.gameObject.AddComponent<Image>();
            tagBackground.sprite = style.Rounded;
            tagBackground.type = Image.Type.Sliced;
            tagBackground.color = ScoringStyle.StarPower;
            tagBackground.raycastTarget = false;
            var tagText = ScoringStyle.CreateText("Text", tag, style.Bold, STAR_POWER_TAG_SIZE,
                TextAlignmentOptions.Capline);
            tagText.color = ScoringStyle.DarkText;
            tagText.text = "×2";
            panel._starPowerTag = tag.gameObject;

            string dim = ColorUtility.ToHtmlStringRGB(ScoringStyle.DimText);
            string gold = ColorUtility.ToHtmlStringRGB(ScoringStyle.Gold);
            string label = $" <size=66%><color=#{dim}>{Localize.Key(comboLabel)}</color></size>";
            panel._comboFormat = "{0}" + label;
            panel._flawlessComboFormat = $"<color=#{gold}>{{0}}</color>" + label;

            return panel;
        }

        /// <param name="combo">Notes hit (or phrases sung in full) in a row.</param>
        /// <param name="isFlawless">Nothing was missed yet: the number is gold.</param>
        /// <param name="bar">How much of the bar is filled, 0 to 1.</param>
        public void Show(ComboScorer scorer, int combo, bool isFlawless, bool isStarPowerActive, float bar)
        {
            bool isGold = isFlawless && combo > 0;
            if ((combo, isGold) != _shownCombo)
            {
                _shownCombo = (combo, isGold);
                _combo.SetText(isGold ? _flawlessComboFormat : _comboFormat, combo);
            }

            int multiplier = (int) Math.Round(scorer.Multiplier * 10);
            if (multiplier != _shownMultiplier)
            {
                _shownMultiplier = multiplier;
                _multiplier.SetText("{0:1}x", multiplier / 10f);
            }

            int percent = ComboScorer.PercentTenths(scorer.Percent);
            if (percent != _shownPercent)
            {
                _shownPercent = percent;
                _percent.SetText("{0:1}%", percent / 10f);
            }

            var look = (scorer.IsMultiplierFull, isStarPowerActive);
            if (look != _shownLook)
            {
                _shownLook = look;
                ShowLook(scorer.IsMultiplierFull, isStarPowerActive);
            }

            _bar.fillAmount = Mathf.Lerp(BORDER / WIDTH, 1f - BORDER / WIDTH, bar);
        }

        private void ShowLook(bool isFull, bool isStarPowerActive)
        {
            var style = ScoringStyle.Instance;
            bool isGold = isFull && !isStarPowerActive;

            _background.sprite = isStarPowerActive ? style.PanelStarPower : isFull ? style.PanelFull : style.PanelNormal;
            _bar.color = isGold ? ScoringStyle.Gold : ScoringStyle.StarPower;
            _multiplier.color = isGold ? ScoringStyle.Gold : Color.white;
            _starPowerTag.SetActive(isStarPowerActive);
        }
    }
}
