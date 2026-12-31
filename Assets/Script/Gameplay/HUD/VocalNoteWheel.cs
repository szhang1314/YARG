using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Gameplay.Player;
using YARG.Gameplay.Scoring;
using YARG.Menu.QolKit;

namespace YARG.Gameplay.HUD
{
    /// <summary>
    /// The half wheel on the left edge of the vocal lane. It turns to the note being sung, so the notes of the scale
    /// roll by on the way up or down: higher ones come in from the top. The note is green while it is on the target.
    /// </summary>
    public class VocalNoteWheel : MonoBehaviour
    {
        // Sizes in canvas units for the stock lane height. The wheel grows and shrinks with the lane
        private const float LANE_HEIGHT = 188f;
        private const float RADIUS = 124f;
        private const float CENTER_X = -26f;
        private const float RIM = 2f;
        private const float TEXT_RADIUS = 85f;
        private const float SUNG_TEXT_RADIUS = 80f;
        private const float TEXT_SIZE = 36f;
        private const float TICK_WIDTH = 1.5f;
        private const float TICK_LENGTH = 5f;
        private const float LONG_TICK_LENGTH = 9f;
        private const float POINTER_LENGTH = 13f;

        private const float DEGREES_PER_NOTE = 30f;
        private const float DEGREES_PER_TICK = DEGREES_PER_NOTE / 4f;

        /// <summary>Enough for the half of the wheel that is on the screen, with one more coming in at each end.</summary>
        private const int LABEL_COUNT = 8;

        /// <summary>The size of the notes that are not being sung, relative to the one that is.</summary>
        private const float OTHER_NOTES_SCALE = 0.62f;

        /// <summary>How far the wheel is behind the voice, in seconds. Hides its shaking and makes the turning visible.</summary>
        private const float TURN_TIME = 0.08f;

        /// <summary>After a jump further than this (in notes), the wheel skips what is in between.</summary>
        private const float MAX_TURN = 12f;

        private const float COLOR_SPEED = 20f;

        private const int TEXTURE_SIZE = 512;

        private static readonly Color HubColor = new Color32(0x0B, 0x10, 0x20, 0xFF);
        private static readonly Color PlateColor = new Color32(0x1D, 0x28, 0x47, 0xFF);
        private static readonly Color EdgeColor = new Color32(0x2B, 0x38, 0x60, 0xFF);
        private static readonly Color RimColor = new Color32(0x73, 0x86, 0xBD, 0xFF);
        private static readonly Color TickColor = new Color32(0x9A, 0xAA, 0xDA, 0xFF);
        private static readonly Color PointerColor = new Color32(0xFF, 0xD1, 0x66, 0xFF);
        private static readonly Color NoteColor = new Color32(0xA9, 0xB5, 0xD3, 0xFF);

        private static Sprite _plateSprite;
        private static Sprite _tickSprite;
        private static Sprite _pointerSprite;

        private readonly TextMeshProUGUI[] _labels = new TextMeshProUGUI[LABEL_COUNT];
        private readonly int[] _labelNotes = new int[LABEL_COUNT];

        private RectTransform _dial;
        private RectTransform _ticks;

        private float _pitch;
        private float _shownPitch;
        private float _turnSpeed;

        private Color _color = NoteColor;
        private Color _shownColor = NoteColor;

        /// <param name="area">The part of the lane that has the notes. The wheel covers its left end.</param>
        /// <param name="pitch">The note the wheel rests at until somebody sings.</param>
        public static VocalNoteWheel Create(Transform area, float pitch)
        {
            if (_plateSprite == null)
            {
                _plateSprite = Draw(TEXTURE_SIZE, 2f * RADIUS, PlateAt);
                _tickSprite = Draw(TEXTURE_SIZE, 2f * RADIUS, TickAt);
                _pointerSprite = Draw(TEXTURE_SIZE / 8, POINTER_LENGTH, PointerAt);
            }

            var rect = QolLayout.Rect("Note Wheel", area).Fill();
            rect.gameObject.AddComponent<RectMask2D>();

            var wheel = rect.gameObject.AddComponent<VocalNoteWheel>();
            wheel._pitch = wheel._shownPitch = pitch;

            wheel._dial = QolLayout.Rect("Dial", rect);
            wheel._dial.anchorMin = wheel._dial.anchorMax = new Vector2(0f, 0.5f);
            wheel.FitToLane();

            wheel.CreateImage("Plate", _plateSprite, 2f * RADIUS, CENTER_X);
            wheel._ticks = wheel.CreateImage("Ticks", _tickSprite, 2f * RADIUS, CENTER_X);
            wheel.CreateImage("Pointer", _pointerSprite, POINTER_LENGTH, CENTER_X + RADIUS - RIM + POINTER_LENGTH / 2f);

            for (int i = 0; i < LABEL_COUNT; i++)
            {
                var label = ScoringStyle.CreateText("Note", wheel._dial, ScoringStyle.Instance.Bold, TEXT_SIZE,
                    TextAlignmentOptions.Capline);
                label.rectTransform.anchorMin = label.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                label.rectTransform.sizeDelta = new Vector2(3f * TEXT_SIZE, TEXT_SIZE);
                wheel._labels[i] = label;
                wheel._labelNotes[i] = int.MinValue;
            }

            wheel.Turn();
            return wheel;
        }

        /// <summary>Turns to a pitch (60 is C4, with cents after the point).</summary>
        public void Sing(float pitch, bool isOnTarget)
        {
            _pitch = pitch;
            _color = isOnTarget ? VocalsPlayer.OnPitchColor : Color.white;
        }

        /// <summary>Nobody is singing: the wheel stays at the last note, which no longer stands out.</summary>
        public void Rest()
        {
            _pitch = Mathf.Round(_pitch);
            _color = NoteColor;
        }

        private void Update()
        {
            _shownPitch = Mathf.Clamp(_shownPitch, _pitch - MAX_TURN, _pitch + MAX_TURN);
            _shownPitch = Mathf.SmoothDamp(_shownPitch, _pitch, ref _turnSpeed, TURN_TIME);
            _shownColor = Color.Lerp(_shownColor, _color, Time.deltaTime * COLOR_SPEED);
            Turn();
        }

        private void Turn()
        {
            // The ticks look the same after every note
            _ticks.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Repeat(_shownPitch, 1f) * DEGREES_PER_NOTE);

            int lowest = Mathf.FloorToInt(_shownPitch) - LABEL_COUNT / 2 + 1;
            for (int note = lowest; note < lowest + LABEL_COUNT; note++)
            {
                // A label keeps its note for as long as that is on the wheel
                int i = (note % LABEL_COUNT + LABEL_COUNT) % LABEL_COUNT;
                var label = _labels[i];
                if (_labelNotes[i] != note)
                {
                    _labelNotes[i] = note;
                    var (name, octave) = VocalsPlayer.GetNoteName(note);
                    label.text = $"{name}<size=60%>{octave}";
                }

                var rotation = Quaternion.Euler(0f, 0f, (note - _shownPitch) * DEGREES_PER_NOTE);
                float nearness = Mathf.Max(0f, 1f - Mathf.Abs(note - _shownPitch));

                var rect = label.rectTransform;
                rect.localRotation = rotation;
                var fromCenter = new Vector3(Mathf.Lerp(TEXT_RADIUS, SUNG_TEXT_RADIUS, nearness), 0f);
                rect.anchoredPosition = new Vector2(CENTER_X, 0f) + (Vector2) (rotation * fromCenter);
                rect.localScale = Vector3.one * Mathf.Lerp(OTHER_NOTES_SCALE, 1f, nearness);
                label.color = Color.Lerp(NoteColor, _shownColor, Mathf.InverseLerp(0.3f, 0.7f, nearness));
            }
        }

        private void OnRectTransformDimensionsChange()
        {
            if (_dial != null) FitToLane();
        }

        private void FitToLane()
        {
            _dial.localScale = Vector3.one * (((RectTransform) transform).rect.height / LANE_HEIGHT);
        }

        private RectTransform CreateImage(string imageName, Sprite sprite, float size, float x)
        {
            var rect = QolLayout.Rect(imageName, _dial);
            rect.sizeDelta = new Vector2(size, size);
            rect.anchoredPosition = new Vector2(x, 0f);

            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            return rect;
        }

        /// <summary>Makes a square picture from the colour of each point, measured from the middle.</summary>
        /// <param name="size">The size it will be shown at, in canvas units. The points are in the same units.</param>
        private static Sprite Draw(int pixels, float size, Func<float, float, float, Color> colorAt)
        {
            float pixel = size / pixels;
            var colors = new Color32[pixels * pixels];
            for (int i = 0; i < colors.Length; i++)
            {
                float x = (i % pixels + 0.5f) * pixel - size / 2f;
                float y = (i / pixels + 0.5f) * pixel - size / 2f;
                colors[i] = colorAt(x, y, pixel);
            }

            var texture = new Texture2D(pixels, pixels, TextureFormat.RGBA32, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
            };
            texture.SetPixels32(colors);
            texture.Apply(true, true);
            return Sprite.Create(texture, new Rect(0f, 0f, pixels, pixels), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect);
        }

        /// <summary>How much of a pixel is covered by a shape whose edge is this far away (inside is positive).</summary>
        private static float Cover(float distance, float pixel) => Mathf.Clamp01(distance / pixel + 0.5f);

        private static Color PlateAt(float x, float y, float pixel)
        {
            // Half a pixel less, or the soft edge would be cut off where the circle touches the edge of the picture
            float fromEdge = RADIUS - pixel / 2f - Mathf.Sqrt(x * x + y * y);
            float share = 1f - fromEdge / RADIUS;

            var color = share < 0.76f
                ? Color.Lerp(HubColor, PlateColor, Mathf.InverseLerp(0.38f, 0.76f, share))
                : Color.Lerp(PlateColor, EdgeColor, Mathf.InverseLerp(0.76f, 1f, share));
            color = Color.Lerp(RimColor, color, Cover(fromEdge - RIM, pixel));
            color.a = Cover(fromEdge, pixel);
            return color;
        }

        private static Color TickAt(float x, float y, float pixel)
        {
            float radius = Mathf.Sqrt(x * x + y * y);
            float angle = Mathf.Atan2(y, x) * Mathf.Rad2Deg;
            int tick = Mathf.RoundToInt(angle / DEGREES_PER_TICK);

            // The long ones are halfway between two notes
            bool isLong = (tick % 4 + 4) % 4 == 2;
            float outer = RADIUS - 2f * RIM;
            float inner = outer - (isLong ? LONG_TICK_LENGTH : TICK_LENGTH);
            float across = radius * Mathf.Abs(Mathf.Sin((angle - tick * DEGREES_PER_TICK) * Mathf.Deg2Rad));

            var color = TickColor;
            color.a = Cover(TICK_WIDTH / 2f - across, pixel) * Cover(Mathf.Min(outer - radius, radius - inner), pixel) *
                (isLong ? 0.95f : 0.5f);
            return color;
        }

        private static Color PointerAt(float x, float y, float pixel)
        {
            // A triangle with its tip on the wheel, as long as it is wide
            float fromTip = x + POINTER_LENGTH / 2f;
            float fromSide = (fromTip / 2f - Mathf.Abs(y)) * 0.894f;

            var color = PointerColor;
            color.a = Cover(fromSide, pixel);
            return color;
        }
    }
}
