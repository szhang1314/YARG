using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Player;
using YARG.Menu.Settings;
using YARG.Settings.Customization;
using YARG.Settings.Metadata;

namespace YARG.Settings.Preview
{
    /// <summary>
    /// A scaled-down UI mock of the in-game vocal lane for the settings preview. It is built from UI rectangles,
    /// but every size and position goes through the same constants and formulas as <see cref="VocalTrack"/>
    /// (view range, semitone height, pitch window, label choice), so it shows what the lane will look like.
    /// It redraws whenever a setting changes, so dragging the sliders updates it live.
    /// </summary>
    public class VocalLanePreview : MonoBehaviour
    {
        // In-game layout: the vocal image is 240 canvas units tall on a 1920-wide canvas (Gameplay.unity) and the
        // vocal camera fits 2 * 1.2 world units (its orthographic size in VocalTrack.prefab) into that height.
        private const float STOCK_LANE_ASPECT = 1920f / 240f;
        private const float CAMERA_HALF_HEIGHT = 1.2f;

        // The note pools sit 0.07 units below the track (see the note in VocalTrack)
        private const float NOTE_POOL_OFFSET = -0.07f;

        // VocalElement.SING_LINE_POS and VocalTrack's standard scroll speed
        private const float SING_LINE_POS = -5f;
        private const float TRACK_SPEED = 5f;

        // VocalNoteElement.NOTE_POINT_PADDING and PITCH_BAND_BRIGHTNESS
        private const float NOTE_POINT_PADDING = 1f / 15f;
        private const float PITCH_BAND_BRIGHTNESS = 0.4f;

        // TextMeshPro world text: one font size point is 0.1 world units. Lyrics use font size 3.3.
        private const float WORLD_UNITS_PER_FONT_POINT = 0.1f;
        private const float LYRIC_FONT_SIZE = 3.3f;

        private const float SIDE_MARGIN = 12f;
        private const float TOP_MARGIN = 12f;

        /// <summary>
        /// A short sample phrase: start/end time (seconds after the sing line) and pitch.
        /// Spans C4..G4, so zoom has a visible effect until the notes fill the lane (about 2.3x).
        /// </summary>
        private static readonly (float Start, float End, int Pitch, string Lyric)[] SampleNotes =
        {
            (0.2f, 0.7f, 60, "Sing"),
            (0.8f, 1.2f, 62, "a"),
            (1.3f, 1.9f, 64, "lit-"),
            (2.0f, 2.3f, 65, "tle"),
            (2.4f, 3.1f, 67, "song"),
            (3.3f, 3.8f, 64, "for"),
            (3.9f, 4.6f, 62, "me"),
        };

        private RectTransform _root;
        private RectTransform _content;
        private float _lastWidth = -1f;

        public static VocalLanePreview Create(Transform parent)
        {
            // Overlapping preview rebuilds must not stack two lanes
            foreach (var old in parent.GetComponentsInChildren<VocalLanePreview>(true))
            {
                Destroy(old.gameObject);
            }

            var go = new GameObject("Vocal Lane Preview", typeof(RectTransform), typeof(LayoutElement),
                typeof(RectMask2D));
            go.layer = parent.gameObject.layer;
            go.GetComponent<LayoutElement>().ignoreLayout = true;

            var root = (RectTransform) go.transform;
            root.SetParent(parent, false);
            root.anchorMin = new Vector2(0f, 1f);
            root.anchorMax = new Vector2(1f, 1f);
            root.pivot = new Vector2(0.5f, 1f);
            root.anchoredPosition = new Vector2(0f, -TOP_MARGIN);
            root.sizeDelta = new Vector2(-2f * SIDE_MARGIN, 0f);

            var preview = go.AddComponent<VocalLanePreview>();
            preview._root = root;
            return preview;
        }

        private void Start()
        {
            SettingsMenu.Instance.SettingChanged += Redraw;
            Redraw();
        }

        private void LateUpdate()
        {
            // The container is sized by the settings menu layout, which may finish after we are created
            if (!Mathf.Approximately(_root.rect.width, _lastWidth))
            {
                Redraw();
            }
        }

        private void OnDestroy()
        {
            if (SettingsMenu.Instance != null)
            {
                SettingsMenu.Instance.SettingChanged -= Redraw;
            }
        }

        private void Redraw()
        {
            float width = _root.rect.width;
            _lastWidth = width;

            if (_content != null)
            {
                Destroy(_content.gameObject);
                _content = null;
            }

            if (width <= 0f)
            {
                return;
            }

            var settings = SettingsManager.Settings;
            float laneHeight = settings.VocalLaneHeight.Value;
            float zoom = settings.VocalPitchZoom.Value;

            // Stock lane height for this width, then the taller lane is a vertical-only stretch
            float stockHeight = width / STOCK_LANE_ASPECT;
            float height = stockHeight * laneHeight;
            _root.sizeDelta = new Vector2(_root.sizeDelta.x, height);

            float unitsX = stockHeight / (2f * CAMERA_HALF_HEIGHT); // pixels per world unit, horizontally
            float unitsY = height / (2f * CAMERA_HALF_HEIGHT);      // pixels per world unit, vertically

            _content = NewRect("Content", _root);
            _content.anchorMin = Vector2.zero;
            _content.anchorMax = Vector2.one;
            _content.offsetMin = Vector2.zero;
            _content.offsetMax = Vector2.zero;

            float WorldX(float x) => width / 2f + x * unitsX;
            float WorldY(float z) => (z + CAMERA_HALF_HEIGHT) * unitsY;

            // Lane background, lyric strip and pitch area
            float pitchBottom = WorldY(VocalTrack.TRACK_BOTTOM + NOTE_POOL_OFFSET);
            float pitchTop = WorldY(VocalTrack.TRACK_TOP_ONE_LANE + NOTE_POOL_OFFSET);
            AddBox("Background", 0f, 0f, width, height, new Color(0.03f, 0.03f, 0.05f, 0.92f));
            AddBox("Pitch Area", 0f, pitchBottom, width, pitchTop - pitchBottom, new Color(0.09f, 0.09f, 0.13f, 1f));
            AddBox("Sing Line", WorldX(SING_LINE_POS) - 1f, pitchBottom, 2f, pitchTop - pitchBottom,
                new Color(1f, 1f, 1f, 0.6f));

            // The view range exactly as VocalTrack computes it for a range covering the sample notes
            int minPitch = int.MaxValue;
            int maxPitch = int.MinValue;
            foreach (var note in SampleNotes)
            {
                minPitch = Mathf.Min(minPitch, note.Pitch);
                maxPitch = Mathf.Max(maxPitch, note.Pitch);
            }

            VocalTrack.GetViewRange(minPitch, maxPitch, zoom, out float viewMin, out float viewMax);
            float semitoneHeight = (VocalTrack.TRACK_TOP_ONE_LANE - VocalTrack.TRACK_BOTTOM) / (viewMax - viewMin);

            float PitchY(float pitch)
            {
                float percent = Mathf.InverseLerp(viewMin, viewMax, pitch);
                float z = Mathf.Lerp(VocalTrack.TRACK_BOTTOM, VocalTrack.TRACK_TOP_ONE_LANE, percent);
                return WorldY(z + NOTE_POOL_OFFSET);
            }

            // Pitch window of the selected engine preset (Expert), as VocalNoteElement draws it
            var vocalsPreset = PresetsTab.GetLastSelectedPreset(CustomContentManager.EnginePresets).Vocals;
            float window = vocalsPreset.PitchWindowX;
            float windowPerfect = window * vocalsPreset.PerfectPitchPercent;
            bool showWindow = settings.ShowVocalPitchWindow.Value && window < 6f;

            var color = VocalTrack.Colors[0];
            var bandColor = new Color(color.r * PITCH_BAND_BRIGHTNESS, color.g * PITCH_BAND_BRIGHTNESS,
                color.b * PITCH_BAND_BRIGHTNESS, 1f);

            float lyricFontPixels = LYRIC_FONT_SIZE * WORLD_UNITS_PER_FONT_POINT * unitsX;
            foreach (var note in SampleNotes)
            {
                float x0 = WorldX(SING_LINE_POS + note.Start * TRACK_SPEED + NOTE_POINT_PADDING);
                float x1 = WorldX(SING_LINE_POS + note.End * TRACK_SPEED - NOTE_POINT_PADDING);
                float y = PitchY(note.Pitch);

                if (showWindow)
                {
                    AddCentredBox("Band", x0, x1, y, 2f * window * semitoneHeight * unitsY, bandColor);
                    AddCentredBox("Stripe", x0, x1, y, 2f * windowPerfect * semitoneHeight * unitsY, color);
                }
                else
                {
                    AddCentredBox("Note", x0, x1, y,
                        VocalTrack.NOTE_WIDTH_MULTIPLIER * semitoneHeight * unitsY, color);
                }

                // Lyrics keep their size at any lane height (the game counter-scales them)
                var lyric = AddText("Lyric", note.Lyric, x0, pitchBottom / 2f, lyricFontPixels, Color.white);
                lyric.rectTransform.pivot = new Vector2(0f, 0.5f);
            }

            // A single singer has the wheel, or the pitch labels when it is switched off
            if (settings.ShowVocalPitchReadout.Value)
            {
                var area = NewRect("Note Area", _content);
                area.anchoredPosition = new Vector2(0f, pitchBottom);
                area.sizeDelta = new Vector2(width, pitchTop - pitchBottom);
                VocalNoteWheel.Create(area, SampleNotes[0].Pitch);
            }
            else if (settings.ShowVocalPitchLabels.Value)
            {
                // Chosen and placed the same way as VocalTrack.UpdatePitchLabels
                int level = VocalTrack.GetPitchLabelLevel(semitoneHeight * laneHeight);
                float labelFontPixels = VocalTrack.PITCH_LABEL_FONT_SIZE * WORLD_UNITS_PER_FONT_POINT * unitsX;
                float halfLabel = VocalTrack.PITCH_LABEL_MIN_SPACING / 2f * unitsX;
                float x = VocalTrack.PITCH_LABEL_LEFT_MARGIN * unitsX;

                for (int pitch = Mathf.CeilToInt(viewMin); pitch <= Mathf.FloorToInt(viewMax); pitch++)
                {
                    var text = VocalTrack.GetPitchLabelText(pitch, level);
                    if (text == null)
                    {
                        continue;
                    }

                    float y = PitchY(pitch);
                    if (y - halfLabel < pitchBottom || y + halfLabel > pitchTop)
                    {
                        continue;
                    }

                    var label = AddText("Pitch Label", text, x, y, labelFontPixels, VocalTrack.PitchLabelColor);
                    label.rectTransform.pivot = new Vector2(0f, 0.5f);
                }
            }
        }

        private static RectTransform NewRect(string name, Transform parent)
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

        private void AddBox(string name, float x, float y, float width, float height, Color color)
        {
            var rect = NewRect(name, _content);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);

            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
        }

        private void AddCentredBox(string name, float x0, float x1, float centreY, float height, Color color)
        {
            AddBox(name, x0, centreY - height / 2f, x1 - x0, height, color);
        }

        private TextMeshProUGUI AddText(string name, string text, float x, float y, float fontSize, Color color)
        {
            var rect = NewRect(name, _content);
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(fontSize * 6f, fontSize * 1.2f);

            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = fontSize;
            label.color = color;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.raycastTarget = false;
            return label;
        }
    }
}
