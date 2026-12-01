using System.Collections.Generic;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Core.Logging;
using YARG.Settings;

namespace YARG.Gameplay.Visuals
{
    public class VocalNoteElement : VocalElement
    {
        private const float NOTE_POINT_PADDING = 1f / 15f;

        public VocalNote NoteRef { get; set; }

        public override double ElementTime => NoteRef.Time;

        protected override float RemovePointOffset => VocalTrack.GetPosForTime(NoteRef.TotalTimeLength);

        [SerializeField]
        private LineRenderer[] _lineRenderers;
        [SerializeField]
        private float[] _lineWidthMultipliers;

        /// <summary>
        /// Brightness of the outer (partial-credit) pitch band relative to the note colour.
        /// The note shader takes its alpha from an edge fade only, so the band is dimmed rather than made transparent.
        /// </summary>
        private const float PITCH_BAND_BRIGHTNESS = 0.4f;

        private readonly List<Vector3> _points = new();

        // With the pitch window shown, the prefab's three stacked lines become:
        // [0] (widest, lowest) the outer band, +-PitchWindow: any credit
        // [1] the inner stripe, +-PitchWindowPerfect: full credit
        // [2] (narrowest, highest) the stock centre line, capped to the inner stripe
        private bool TryGetPitchWindow(out float window, out float windowPerfect)
        {
            window = windowPerfect = 0f;
            return SettingsManager.Settings.ShowVocalPitchWindow.Value &&
                VocalTrack.TryGetPitchWindow(NoteRef.HarmonyPart, out window, out windowPerfect);
        }

        protected override void InitializeElement()
        {
            var color = Player.VocalTrack.Colors[NoteRef.HarmonyPart];
            var bandColor = TryGetPitchWindow(out _, out _)
                ? new Color(color.r * PITCH_BAND_BRIGHTNESS, color.g * PITCH_BAND_BRIGHTNESS, color.b * PITCH_BAND_BRIGHTNESS, color.a)
                : color;

            // Set line color
            MaterialPropertyInstance.Instance.Clear();
            for (int lineIndex = 0; lineIndex < _lineRenderers.Length; lineIndex++)
            {
                MaterialPropertyInstance.Instance.SetColor("_BaseColor", lineIndex == 0 ? bandColor : color);
                _lineRenderers[lineIndex].SetPropertyBlock(MaterialPropertyInstance.Instance);
            }

            YargLogger.Assert(_lineRenderers.Length == _lineWidthMultipliers.Length, "Line renderer count does not match width multiplier count!");
            UpdateLinePoints();
        }

        public void UpdateLinePoints()
        {
            // Create points
            _points.Clear();
            foreach (var note in NoteRef.AllNotes)
            {
                var z = VocalTrack.GetPosForPitch(note.Pitch);

                _points.Add(new Vector3(VocalTrack.GetPosForTime(note.Time - NoteRef.Time),    0f, z));
                _points.Add(new Vector3(VocalTrack.GetPosForTime(note.TimeEnd - NoteRef.Time), 0f, z));
            }

            // Add padding on the note (start and end)
            if (_points.Count >= 2)
            {
                _points[0] = _points[0].AddX(NOTE_POINT_PADDING);
                _points[^1] = _points[^1].AddX(-NOTE_POINT_PADDING);
            }

            // Set line info
            float width = VocalTrack.CurrentNoteWidth;
            bool showWindow = TryGetPitchWindow(out float window, out float windowPerfect);
            float bandWidth = 2f * window * VocalTrack.SemitoneHeight;
            float stripeWidth = 2f * windowPerfect * VocalTrack.SemitoneHeight;
            for (int lineIndex = 0; lineIndex < _lineRenderers.Length; lineIndex++)
            {
                var line = _lineRenderers[lineIndex];

                // Would have liked to just use widthMultiplier here, but
                // that doesn't seem to work correctly for some reason
                float lineWidth = width * _lineWidthMultipliers[lineIndex];
                if (showWindow)
                {
                    lineWidth = lineIndex switch
                    {
                        0 => bandWidth,
                        1 => stripeWidth,
                        _ => Mathf.Min(lineWidth, stripeWidth)
                    };
                }
                line.startWidth = lineWidth;
                line.endWidth = lineWidth;

                line.positionCount = _points.Count;
                for (int pointIndex = 0; pointIndex < _points.Count; pointIndex++)
                {
                    line.SetPosition(pointIndex, _points[pointIndex]);
                }
            }
        }

        protected override void UpdateElement()
        {
        }

        protected override void HideElement()
        {
        }
    }
}
