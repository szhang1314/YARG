using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Gameplay.Player;

namespace YARG.Menu.PitchPractice
{
    /// <summary>
    /// A simplified vertical vocal lane for the pitch practice screen, built from UI rectangles.
    /// The target note is drawn the way <c>qol/vocal-pitch-band</c> draws gameplay notes: a dim outer band of
    /// ±PitchWindow (where credit is nonzero) and a solid stripe of ±PitchWindowPerfect (full credit), in the
    /// harmony-1 vocal colour at the same 40% band brightness. Pitch labels come from
    /// <see cref="VocalTrack.GetPitchLabelText"/>, the helper the in-game lane uses.
    /// The sung pitch is shown as a needle at the "now" line plus a trail scrolling to the left, already folded
    /// into the target's octave (the engine ignores octaves, so the needle is always within ±6 semitones).
    /// </summary>
    public class PitchPracticeLane : MonoBehaviour
    {
        /// <summary>Semitones shown above and below the target. Folded pitches are at most 6 away, so they always fit.</summary>
        private const float HALF_RANGE = 7f;

        private const float TRAIL_SECONDS = 3f;
        private const int TRAIL_CAPACITY = 128;
        private const float NOW_LINE_FRACTION = 0.78f;
        private const float LABEL_FONT_SIZE = 22f;
        private const float LABEL_COLUMN_WIDTH = 64f;
        private const float DOT_SIZE = 9f;
        private const float NEEDLE_SIZE = 22f;

        // VocalNoteElement.PITCH_BAND_BRIGHTNESS
        private const float PITCH_BAND_BRIGHTNESS = 0.4f;

        public static readonly Color FullColor = new(0.35f, 1f, 0.45f, 1f);
        public static readonly Color PartialColor = new(1f, 0.83f, 0.23f, 1f);
        public static readonly Color OutColor = new(1f, 0.35f, 0.3f, 1f);

        private struct TrailSample
        {
            public float Time;
            public float Pitch;
            public Color Color;
        }

        private RectTransform _root;
        private RectTransform _static;
        private RectTransform _needle;
        private Image _needleImage;
        private RectTransform _band;
        private RectTransform _stripe;
        private RectTransform _centreLine;
        private readonly List<Image> _dots = new();
        private readonly Queue<TrailSample> _trail = new();

        private int _target = 60;
        private float _window = 1f;
        private float _windowPerfect = 0.6f;
        private bool _hasTarget;
        private Vector2 _lastSize;

        private float? _livePitch;
        private Color _liveColor;

        public static PitchPracticeLane Create(RectTransform parent)
        {
            var go = new GameObject("Pitch Practice Lane", typeof(RectTransform), typeof(RectMask2D));
            var rect = (RectTransform) go.transform;
            rect.SetParent(parent, false);

            var lane = go.AddComponent<PitchPracticeLane>();
            lane._root = rect;
            lane.Build();
            return lane;
        }

        public void SetTarget(int target, float window, float windowPerfect)
        {
            _target = target;
            _window = window;
            _windowPerfect = windowPerfect;
            _hasTarget = true;
            _trail.Clear();
            _livePitch = null;
            Layout();
        }

        /// <summary>Adds one mic update (already folded to the target's octave) to the trail.</summary>
        public void AddSample(float foldedPitch, Color color)
        {
            _trail.Enqueue(new TrailSample { Time = Time.unscaledTime, Pitch = foldedPitch, Color = color });
            while (_trail.Count > TRAIL_CAPACITY)
            {
                _trail.Dequeue();
            }
        }

        /// <summary>The needle's pitch and colour, or null to hide it (no voice detected).</summary>
        public void SetLivePitch(float? foldedPitch, Color color)
        {
            _livePitch = foldedPitch;
            _liveColor = color;
        }

        private void Build()
        {
            AddImage("Background", _root, new Color(0.04f, 0.04f, 0.07f, 0.95f), stretch: true);

            _static = NewRect("Static", _root);
            Stretch(_static);

            var color = VocalTrack.Colors[0];
            var bandColor = new Color(color.r * PITCH_BAND_BRIGHTNESS, color.g * PITCH_BAND_BRIGHTNESS,
                color.b * PITCH_BAND_BRIGHTNESS, 1f);

            _band = AddImage("Pitch Window", _root, bandColor).rectTransform;
            _stripe = AddImage("Perfect Window", _root, color).rectTransform;
            _centreLine = AddImage("Target Line", _root, new Color(1f, 1f, 1f, 0.7f)).rectTransform;

            for (int i = 0; i < TRAIL_CAPACITY; i++)
            {
                var dot = AddImage("Trail", _root, Color.white);
                dot.rectTransform.sizeDelta = new Vector2(DOT_SIZE, DOT_SIZE);
                dot.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                dot.enabled = false;
                _dots.Add(dot);
            }

            _needleImage = AddImage("Needle", _root, Color.white);
            _needle = _needleImage.rectTransform;
            _needle.pivot = new Vector2(0.5f, 0.5f);
            _needle.sizeDelta = new Vector2(NEEDLE_SIZE, NEEDLE_SIZE);
            _needle.localRotation = Quaternion.Euler(0f, 0f, 45f);
            _needleImage.enabled = false;
        }

        private void LateUpdate()
        {
            var size = _root.rect.size;
            if (size != _lastSize)
            {
                Layout();
            }

            UpdateDynamic();
        }

        private float PitchToY(float pitch)
        {
            float height = _root.rect.height;
            return Mathf.InverseLerp(_target - HALF_RANGE, _target + HALF_RANGE, pitch) * height;
        }

        private float SemitoneHeight => _root.rect.height / (2f * HALF_RANGE);

        private float NowX => LABEL_COLUMN_WIDTH + (_root.rect.width - LABEL_COLUMN_WIDTH) * NOW_LINE_FRACTION;

        /// <summary>Rebuilds everything that only changes with the target or the lane size.</summary>
        private void Layout()
        {
            _lastSize = _root.rect.size;
            float width = _lastSize.x;

            for (int i = _static.childCount - 1; i >= 0; i--)
            {
                Destroy(_static.GetChild(i).gameObject);
            }

            _band.gameObject.SetActive(_hasTarget);
            _stripe.gameObject.SetActive(_hasTarget);
            _centreLine.gameObject.SetActive(_hasTarget);
            if (!_hasTarget || width <= 0f)
            {
                return;
            }

            float semitone = SemitoneHeight;
            float laneLeft = LABEL_COLUMN_WIDTH;
            float laneWidth = width - LABEL_COLUMN_WIDTH;

            // Semitone grid, a bit brighter on naturals
            int low = Mathf.CeilToInt(_target - HALF_RANGE);
            int high = Mathf.FloorToInt(_target + HALF_RANGE);
            for (int pitch = low; pitch <= high; pitch++)
            {
                int pitchClass = ((pitch % 12) + 12) % 12;
                bool natural = pitchClass is 0 or 2 or 4 or 5 or 7 or 9 or 11;
                var line = AddImage("Grid", _static, new Color(1f, 1f, 1f, natural ? 0.1f : 0.04f));
                Place(line.rectTransform, laneLeft, PitchToY(pitch) - 0.5f, laneWidth, 1f);
            }

            // Sing line at "now"
            var now = AddImage("Now Line", _static, new Color(1f, 1f, 1f, 0.35f));
            Place(now.rectTransform, NowX - 1f, 0f, 2f, _lastSize.y);

            // Pitch labels: the same natural-note choice as the in-game lane. The level helper takes the semitone
            // spacing in world units where a label line is PITCH_LABEL_FONT_SIZE / 10 units tall, so convert pixels.
            float worldPerPixel = VocalTrack.PITCH_LABEL_FONT_SIZE * 0.1f / LABEL_FONT_SIZE;
            int level = VocalTrack.GetPitchLabelLevel(semitone * worldPerPixel);
            for (int pitch = low; pitch <= high; pitch++)
            {
                var text = VocalTrack.GetPitchLabelText(pitch, level);
                if (text == null)
                {
                    continue;
                }

                var label = AddText("Pitch Label", _static, text, LABEL_FONT_SIZE, VocalTrack.PitchLabelColor,
                    TextAlignmentOptions.MidlineLeft);
                Place(label.rectTransform, 10f, PitchToY(pitch) - LABEL_FONT_SIZE * 0.6f, LABEL_COLUMN_WIDTH,
                    LABEL_FONT_SIZE * 1.2f);
            }

            // The target: outer band, full-credit stripe and the exact pitch
            float y = PitchToY(_target);
            Place(_band, laneLeft, y - _window * semitone, laneWidth, 2f * _window * semitone);
            Place(_stripe, laneLeft, y - _windowPerfect * semitone, laneWidth, 2f * _windowPerfect * semitone);
            Place(_centreLine, laneLeft, y - 1f, laneWidth, 2f);
        }

        private void UpdateDynamic()
        {
            float now = Time.unscaledTime;
            float nowX = NowX;
            float pixelsPerSecond = (nowX - LABEL_COLUMN_WIDTH) / TRAIL_SECONDS;

            int i = 0;
            foreach (var sample in _trail)
            {
                float x = nowX - (now - sample.Time) * pixelsPerSecond;
                var dot = _dots[i++];
                if (x < LABEL_COLUMN_WIDTH)
                {
                    dot.enabled = false;
                    continue;
                }

                dot.enabled = true;
                dot.color = sample.Color;
                dot.rectTransform.anchoredPosition = new Vector2(x, PitchToY(sample.Pitch));
            }

            for (; i < _dots.Count; i++)
            {
                _dots[i].enabled = false;
            }

            _needleImage.enabled = _hasTarget && _livePitch.HasValue;
            if (_needleImage.enabled)
            {
                _needleImage.color = _liveColor;
                _needle.anchoredPosition = new Vector2(nowX, PitchToY(_livePitch.Value));
            }
        }

        #region UI helpers

        internal static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rect = (RectTransform) go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = Vector2.zero;
            return rect;
        }

        internal static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        internal static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }

        internal static Image AddImage(string name, Transform parent, Color color, bool stretch = false)
        {
            var rect = NewRect(name, parent);
            if (stretch)
            {
                Stretch(rect);
            }

            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        internal static TextMeshProUGUI AddText(string name, Transform parent, string text, float fontSize, Color color,
            TextAlignmentOptions alignment)
        {
            // YARG's menu font via the QoL kit (the lane keeps its own drawing and colours)
            var label = YARG.Menu.QolKit.QolText.Create(name, parent, YARG.Menu.QolKit.QolTextStyle.Caption, alignment);
            label.overflowMode = TextOverflowModes.Overflow;
            var rect = label.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.zero;
            rect.pivot = Vector2.zero;
            label.gameObject.layer = parent.gameObject.layer;
            label.text = text;
            label.fontSize = fontSize;
            label.color = color;
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;
            return label;
        }

        #endregion
    }
}
