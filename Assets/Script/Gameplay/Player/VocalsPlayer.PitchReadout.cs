using TMPro;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Settings;

namespace YARG.Gameplay.Player
{
    // QoL: the note being sung ("F#4"), on the wheel at the left edge of the lane or beside the sing needle.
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
        public static readonly Color OnPitchColor = new Color32(0x7C, 0xE3, 0x8B, 0xFF);

        private TextMeshPro _pitchReadout;
        private string _pitchReadoutText;

        /// <summary>The name and octave of a note: 60 is C and 4.</summary>
        public static (string Name, int Octave) GetNoteName(int pitch) =>
            (SharpNoteNames[(pitch % 12 + 12) % 12], Mathf.FloorToInt(pitch / 12f) - 1);

        /// <summary>
        /// The note being sung, with its real octave; green while it is on the target. A single singer has it on the
        /// wheel. Several have it beside their own needle, where it is shown and hidden with the needle.
        /// </summary>
        private void UpdatePitchReadout(VocalNote target, float targetPitch, float sung)
        {
            bool isOnTarget = target is not null && !target.IsNonPitched && targetPitch >= 0f &&
                Mathf.Abs(GetPitchDistanceIgnoringOctave(targetPitch, sung).Distance) * 100f <= ON_PITCH_CENTS;

            var wheel = GameManager.VocalTrack.NoteWheel;
            if (wheel != null) wheel.Sing(sung, isOnTarget);

            if (wheel != null || !SettingsManager.Settings.ShowVocalPitchReadout.Value)
            {
                if (_pitchReadout != null) _pitchReadout.gameObject.SetActive(false);
                return;
            }

            if (_pitchReadout == null && !CreatePitchReadout()) return;
            _pitchReadout.gameObject.SetActive(true);

            var (name, octave) = GetNoteName(Mathf.RoundToInt(sung));
            string text = name + octave;
            if (text != _pitchReadoutText)
            {
                _pitchReadoutText = text;
                _pitchReadout.text = text;
            }

            _pitchReadout.color = isOnTarget ? OnPitchColor : ReadoutColor;
        }

        private void HidePitchReadout()
        {
            if (_pitchReadout != null) _pitchReadout.gameObject.SetActive(false);

            var wheel = GameManager.VocalTrack.NoteWheel;
            if (wheel != null) wheel.Rest();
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
