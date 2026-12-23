using TMPro;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Settings;

namespace YARG.Gameplay.Player
{
    // QoL: live pitch readout beside the sing needle ("F#4 · 20 cents flat").
    public partial class VocalsPlayer
    {
        private static readonly string[] SharpNoteNames =
        {
            "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"
        };

        /// <summary>Within this many cents of the target counts as on pitch.</summary>
        private const float ON_PITCH_CENTS = 10f;

        /// <summary>Where the text ends, just left of the needle (the needle's tip is at 0).</summary>
        private const float READOUT_RIGHT_EDGE = -0.6f;

        private static readonly Color ReadoutColor = new(1f, 1f, 1f, 0.9f);
        private static readonly Color OnPitchColor = new Color32(0x7C, 0xE3, 0x8B, 0xFF);

        private TextMeshPro _pitchReadout;
        private string _pitchReadoutText;

        /// <summary>
        /// The note being sung (with its real octave) and, when there is a pitched target, how far off it is:
        /// cents within a semitone, semitones beyond. Shown and hidden with the needle.
        /// </summary>
        private void UpdatePitchReadout(VocalNote target, float targetPitch, float sung)
        {
            bool show = SettingsManager.Settings.ShowVocalPitchReadout.Value;
            if (!show)
            {
                HidePitchReadout();
                return;
            }

            if (_pitchReadout == null && !CreatePitchReadout()) return;
            _pitchReadout.gameObject.SetActive(true);

            int nearest = Mathf.RoundToInt(sung);
            string text = SharpNoteNames[(nearest % 12 + 12) % 12] + (Mathf.FloorToInt(nearest / 12f) - 1);
            var color = ReadoutColor;

            if (target is not null && !target.IsNonPitched && targetPitch >= 0f)
            {
                (float distance, _) = GetPitchDistanceIgnoringOctave(targetPitch, sung);
                float cents = distance * 100f;
                if (Mathf.Abs(cents) <= ON_PITCH_CENTS)
                {
                    text += " · on pitch";
                    color = OnPitchColor;
                }
                else if (Mathf.Abs(distance) < 1f)
                {
                    text += $" · {Mathf.RoundToInt(Mathf.Abs(cents))} cents {(cents < 0f ? "flat" : "sharp")}";
                }
                else
                {
                    text += $" · {Mathf.Abs(distance):0.#} semitones {(distance < 0f ? "low" : "high")}";
                }
            }

            if (text != _pitchReadoutText)
            {
                _pitchReadoutText = text;
                _pitchReadout.text = text;
            }

            _pitchReadout.color = color;
        }

        private void HidePitchReadout()
        {
            if (_pitchReadout != null) _pitchReadout.gameObject.SetActive(false);
        }

        private bool CreatePitchReadout()
        {
            var template = GameManager.VocalTrack != null ? GameManager.VocalTrack.LyricTextTemplate : null;
            if (template == null) return false;

            var readoutObject = new GameObject("Pitch Readout");
            readoutObject.layer = _needleVisualContainer.layer;

            // Not under the needle, which is stretched and turns with the singer. The player itself only moves up and
            // down with the pitch
            readoutObject.transform.SetParent(transform, false);

            _pitchReadout = readoutObject.AddComponent<TextMeshPro>();
            _pitchReadout.font = template.font;
            _pitchReadout.fontSharedMaterial = template.fontSharedMaterial;
            _pitchReadout.fontSize = VocalTrack.PITCH_LABEL_FONT_SIZE;
            _pitchReadout.fontStyle = FontStyles.Bold;
            _pitchReadout.alignment = TextAlignmentOptions.MidlineRight;
            _pitchReadout.textWrappingMode = TextWrappingModes.NoWrap;
            _pitchReadout.rectTransform.pivot = new Vector2(1f, 0.5f);
            _pitchReadout.rectTransform.sizeDelta = new Vector2(2f, VocalTrack.PITCH_LABEL_MIN_SPACING);
            _pitchReadout.transform.localPosition = new Vector3(READOUT_RIGHT_EDGE, 0f, 0f);
            _pitchReadout.transform.localRotation = template.transform.localRotation;

            return true;
        }
    }
}
