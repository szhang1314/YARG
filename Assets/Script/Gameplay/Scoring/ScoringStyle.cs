using TMPro;
using UnityEngine;
using YARG.Menu.QolKit;

namespace YARG.Gameplay.Scoring
{
    /// <summary>
    /// The fonts, art and colours of combo scoring, shared by the highway, the singers' display and the results.
    /// </summary>
    public class ScoringStyle : ScriptableObject
    {
        // Counts and shares of a judgement: PERFECT, EARLY, LATE, MISS
        private static readonly Color[] _judgementColors =
        {
            new Color32(0xFF, 0xD6, 0x42, 0xFF),
            new Color32(0x3F, 0xA7, 0xF5, 0xFF),
            new Color32(0xFF, 0x7F, 0x32, 0xFF),
            new Color32(0xE0, 0x28, 0x5A, 0xFF),
        };

        // Words over the highway need to be brighter to be read
        private static readonly Color[] _wordColors =
        {
            new Color32(0xFF, 0xD6, 0x42, 0xFF),
            new Color32(0x6C, 0xC0, 0xFF, 0xFF),
            new Color32(0xFF, 0x8F, 0x4A, 0xFF),
            new Color32(0xFF, 0x4B, 0x7C, 0xFF),
        };

        public static readonly Color Gold = _judgementColors[(int) Judgement.Perfect];
        public static readonly Color StarPower = new Color32(0x2E, 0xD9, 0xFF, 0xFF);
        public static readonly Color DarkText = new Color32(0x00, 0x22, 0x2B, 0xFF);
        public static readonly Color DimText = new Color32(0xA2, 0xA5, 0xCB, 0xFF);

        private static ScoringStyle _instance;

        public static ScoringStyle Instance
        {
            get
            {
                if (_instance == null)
                {
                    _instance = Resources.Load<ScoringStyle>(nameof(ScoringStyle));
                }

                return _instance;
            }
        }

        [Header("Fonts")]
        public TMP_FontAsset Medium;
        public TMP_FontAsset SemiBold;
        public TMP_FontAsset Bold;
        public TMP_FontAsset BoldItalic;

        [Header("Combo Panel")]
        public Sprite PanelNormal;
        public Sprite PanelFull;
        public Sprite PanelStarPower;
        public Sprite PanelBar;

        [Header("Shapes")]
        public Sprite Rounded;
        public Sprite RoundedLeft;

        public static Color ColorOf(Judgement judgement) => _judgementColors[(int) judgement];

        public static Color WordColorOf(Judgement judgement) => _wordColors[(int) judgement];

        /// <summary>One line of text that fills its parent.</summary>
        public static TextMeshProUGUI CreateText(string name, Transform parent, TMP_FontAsset font, float size,
            TextAlignmentOptions alignment)
        {
            var text = QolLayout.Rect(name, parent).Fill().gameObject.AddComponent<TextMeshProUGUI>();
            text.font = font;
            text.fontSize = size;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            return text;
        }
    }
}
