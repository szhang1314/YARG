using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Visuals;
using YARG.Helpers.Extensions;
using YARG.Menu.QolKit;
using YARG.Settings;

namespace YARG.Gameplay.Player
{
    // QoL vocal lane view: phrase-following pitch ranges, the wheel with the note being sung, and pitch labels.
    public partial class VocalTrack
    {
        /// <summary>
        /// The longest a phrase-following range shift may take, in seconds.
        /// </summary>
        private const double MAX_FOLLOW_SHIFT_TIME = 0.5;

        /// <summary>
        /// Phrases starting closer than this (in seconds) to the previous range shift share its range.
        /// </summary>
        private const double MIN_FOLLOW_SEGMENT_TIME = 1.0;

        /// <summary>
        /// The TextMeshPro font size of the pitch labels (lyrics use 3.3).
        /// </summary>
        public const float PITCH_LABEL_FONT_SIZE = 1.5f;

        /// <summary>
        /// The minimum distance between two pitch labels, in unstretched world units.
        /// Slightly more than one line of <see cref="PITCH_LABEL_FONT_SIZE"/> text, so labels never overlap.
        /// </summary>
        public const float PITCH_LABEL_MIN_SPACING = 0.17f;

        /// <summary>
        /// Gap between the left edge of the screen and the pitch labels, in world units.
        /// </summary>
        public const float PITCH_LABEL_LEFT_MARGIN = 0.25f;

        public static readonly Color PitchLabelColor = new(1f, 1f, 1f, 0.85f);

        /// <summary>The lyric text template (font, material, camera-facing rotation), for other vocal HUD text.</summary>
        public TextMeshPro LyricTextTemplate => _lyricContainer != null ? _lyricContainer.LyricTextTemplate : null;

        /// <summary>
        /// Natural note names by pitch class. Sharps/flats are never labelled.
        /// </summary>
        private static readonly string[] NaturalNoteNames =
        {
            "C", null, "D", null, "E", "F", null, "G", null, "A", null, "B"
        };

        /// <summary>
        /// Label density levels, densest first: the natural pitch classes labelled at each level and the
        /// smallest gap (in semitones) between two labels at that level.
        /// </summary>
        private static readonly (int[] PitchClasses, int MinGap)[] PitchLabelLevels =
        {
            (new[] { 0, 2, 4, 5, 7, 9, 11 }, 1), // every natural note
            (new[] { 0, 4, 7 }, 3),              // C, E, G
            (new[] { 0, 7 }, 5),                 // C, G
            (new[] { 0 }, 12),                   // C only
        };

        /// <summary>
        /// The wheel that shows the note being sung. There is none (null) when it is switched off, or with several
        /// singers, who each have their note beside their own needle.
        /// </summary>
        public VocalNoteWheel NoteWheel => _isNoteWheelShown ? _noteWheel : null;

        private VocalNoteWheel _noteWheel;
        private RectTransform _noteArea;
        private bool _isNoteWheelShown;

        private Transform _pitchLabelContainer;
        private readonly List<TextMeshPro> _pitchLabels = new();
        private Vector3 _pitchLabelState = new(float.NaN, float.NaN, float.NaN);

        /// <summary>
        /// Picks the densest label level whose labels do not overlap.
        /// </summary>
        /// <param name="semitoneSpacing">The on-screen height of one semitone, in unstretched world units.</param>
        public static int GetPitchLabelLevel(float semitoneSpacing)
        {
            for (int level = 0; level < PitchLabelLevels.Length - 1; level++)
            {
                if (PitchLabelLevels[level].MinGap * semitoneSpacing >= PITCH_LABEL_MIN_SPACING)
                {
                    return level;
                }
            }

            return PitchLabelLevels.Length - 1;
        }

        /// <summary>
        /// Gets the label text for a semitone at a label level, or null if it is not labelled.
        /// C notes carry their octave (MIDI 60 = C4, matching <see cref="VocalNote.Octave"/>) so the octave is
        /// always readable; the other notes are just letters to keep the labels small.
        /// </summary>
        public static string GetPitchLabelText(int pitch, int level)
        {
            int pitchClass = ((pitch % 12) + 12) % 12;
            if (Array.IndexOf(PitchLabelLevels[level].PitchClasses, pitchClass) < 0)
            {
                return null;
            }

            var name = NaturalNoteNames[pitchClass];
            return pitchClass == 0 ? name + (pitch / 12 - 1) : name;
        }

        /// <summary>
        /// When "Vocal Zoom Follows Phrases" is on, replaces the chart's range shifts with one shift in the gap
        /// before each phrase. Each shift's range covers every pitched note that can be on screen until the next
        /// shift (including the look-ahead to the right of the sing line), so notes never sit clamped at the edge.
        /// </summary>
        private void ApplyPhraseFollowingRanges()
        {
            if (!SettingsManager.Settings.VocalZoomFollowsPhrases.Value)
            {
                return;
            }

            // Collect every pitched note (with its slide children) and every phrase start
            var notes = new List<(double Start, double End, float Min, float Max)>();
            var phraseStarts = new List<(double Time, uint Tick)>();
            foreach (var part in _vocalsTrack.Parts)
            {
                foreach (var phrase in part.NotePhrases)
                {
                    if (phrase.IsPercussion)
                    {
                        continue;
                    }

                    bool phraseStarted = false;
                    foreach (var note in phrase.PhraseParentNote.ChildNotes)
                    {
                        float min = float.MaxValue;
                        float max = float.MinValue;
                        foreach (var child in note.AllNotes)
                        {
                            if (child.IsNonPitched)
                            {
                                continue;
                            }

                            min = Math.Min(min, child.Pitch);
                            max = Math.Max(max, child.Pitch);
                        }

                        if (min > max)
                        {
                            continue;
                        }

                        notes.Add((note.Time, note.TotalTimeEnd, min, max));
                        if (!phraseStarted)
                        {
                            phraseStarts.Add((note.Time, note.Tick));
                            phraseStarted = true;
                        }
                    }
                }
            }

            if (notes.Count == 0)
            {
                return;
            }

            phraseStarts.Sort((a, b) => a.Time.CompareTo(b.Time));

            // Where each range shift starts: the end of the last note before the phrase (the gap)
            var shiftStarts = new List<(double Time, double Length, uint Tick)>();
            foreach (var (phraseTime, phraseTick) in phraseStarts)
            {
                double gapStart = double.NegativeInfinity;
                foreach (var note in notes)
                {
                    if (note.Start < phraseTime)
                    {
                        gapStart = Math.Max(gapStart, Math.Min(note.End, phraseTime));
                    }
                }

                if (shiftStarts.Count == 0)
                {
                    // The first range is applied directly (see SetRange), so its timing doesn't matter
                    shiftStarts.Add((phraseTime, 0, phraseTick));
                    continue;
                }

                if (phraseTime - shiftStarts[^1].Time < MIN_FOLLOW_SEGMENT_TIME)
                {
                    continue;
                }

                gapStart = Math.Max(gapStart, shiftStarts[^1].Time);
                shiftStarts.Add((gapStart, Math.Min(phraseTime - gapStart, MAX_FOLLOW_SHIFT_TIME), phraseTick));
            }

            // Visible time either side of the sing line
            float halfWidth = GetVisibleHalfWidth();
            double ahead = Math.Min(SPAWN_TIME_OFFSET, halfWidth - VocalElement.SING_LINE_POS + 1f) / TrackSpeed;
            double behind = Math.Max(0f, halfWidth + VocalElement.SING_LINE_POS) / TrackSpeed;

            var shifts = new List<VocalsRangeShift>();
            for (int i = 0; i < shiftStarts.Count; i++)
            {
                double windowStart = i == 0 ? double.NegativeInfinity : shiftStarts[i].Time - behind;
                double windowEnd = i + 1 < shiftStarts.Count ? shiftStarts[i + 1].Time + ahead : double.PositiveInfinity;

                float min = float.MaxValue;
                float max = float.MinValue;
                foreach (var note in notes)
                {
                    if (note.End >= windowStart && note.Start <= windowEnd)
                    {
                        min = Math.Min(min, note.Min);
                        max = Math.Max(max, note.Max);
                    }
                }

                if (min > max)
                {
                    continue;
                }

                var (time, length, tick) = shiftStarts[i];
                shifts.Add(new VocalsRangeShift(min, max, time, length, tick, 0));
            }

            if (shifts.Count == 0)
            {
                return;
            }

            _vocalsTrack.RangeShifts.Clear();
            _vocalsTrack.RangeShifts.AddRange(shifts);
        }

        /// <summary>
        /// Half the visible width of the vocal view, in world units. The taller-lane stretch is vertical only,
        /// so this is the same for any lane height.
        /// </summary>
        private float GetVisibleHalfWidth()
        {
            const float FALLBACK_HALF_WIDTH = 9.6f; // 16:9 at the stock lane height

            if (_vocalsImage == null)
            {
                return FALLBACK_HALF_WIDTH;
            }

            float stockHeightPixels = _vocalsImage.ToScreenSpace().height / LaneHeightMultiplier;
            if (stockHeightPixels <= 0f)
            {
                return FALLBACK_HALF_WIDTH;
            }

            return _trackCamera.orthographicSize * Screen.width / stockHeightPixels;
        }

        /// <summary>
        /// Shows or hides the wheel and keeps it on the part of the lane that has the notes: above the lyrics, and
        /// below those at the top in harmonies.
        /// </summary>
        private void UpdateNoteWheel()
        {
            _isNoteWheelShown = SettingsManager.Settings.ShowVocalPitchReadout.Value && _vocalPlayers.Count == 1;
            if (_noteWheel == null)
            {
                if (!_isNoteWheelShown)
                {
                    return;
                }

                _noteArea = QolLayout.Rect("Note Area", _vocalsImage);
                _noteArea.SetAsFirstSibling();
                _noteWheel = VocalNoteWheel.Create(_noteArea, GetFirstPitch(_vocalPlayers[0].Player.Profile.HarmonyIndex));
            }

            _noteArea.gameObject.SetActive(_isNoteWheelShown);

            float bottom = GetHeightOnImage(TRACK_BOTTOM);
            float top = GetHeightOnImage(_currentTrackTop);
            if (_noteArea.anchorMin.y != bottom || _noteArea.anchorMax.y != top)
            {
                _noteArea.Anchor(0f, bottom, 1f, top);
            }
        }

        /// <summary>
        /// Where a position on the lane is on the screen, as a share of the height of the lane's image. The lane itself
        /// is drawn right below the stats, which is not exactly where the image is.
        /// </summary>
        private float GetHeightOnImage(float notePosition)
        {
            var position = _notePools[0].transform.TransformPoint(0f, 0f, notePosition);
            var image = _vocalsImage.ToScreenSpace();
            return (_trackCamera.WorldToViewportPoint(position).y * Screen.height - image.yMin) / image.height;
        }

        /// <summary>The first note there is to sing, C4 if there is none.</summary>
        private float GetFirstPitch(int partIndex)
        {
            foreach (var phrase in _vocalsTrack.Parts[partIndex].NotePhrases)
            {
                foreach (var note in phrase.PhraseParentNote.ChildNotes)
                {
                    if (!note.IsPercussion && !note.IsNonPitched)
                    {
                        return note.Pitch;
                    }
                }
            }

            return 60f;
        }

        /// <summary>
        /// Draws note names along the left edge of the lane for the current view range, unless the wheel is there.
        /// </summary>
        private void UpdatePitchLabels()
        {
            bool show = SettingsManager.Settings.ShowVocalPitchLabels.Value && !_isNoteWheelShown;
            if (_pitchLabelContainer == null)
            {
                if (!show)
                {
                    return;
                }

                // Same space as the notes (the note pools carry the spawner offset)
                var notePool = _notePools[0].transform;
                var container = new GameObject("Pitch Labels");
                container.layer = notePool.gameObject.layer;
                _pitchLabelContainer = container.transform;
                _pitchLabelContainer.SetParent(notePool.parent, false);
                _pitchLabelContainer.localPosition = notePool.localPosition;
            }

            _pitchLabelContainer.gameObject.SetActive(show);
            if (!show)
            {
                return;
            }

            // The left edge of the screen in camera space. Camera x is track x (the camera only looks down).
            var projection = _trackCamera.projectionMatrix;
            float leftEdge = (-1f - projection.m03) / projection.m00;

            // Only rebuild when something visible changed
            var state = new Vector3(_viewRange.Min, _viewRange.Max, leftEdge);
            if (state == _pitchLabelState)
            {
                return;
            }

            _pitchLabelState = state;

            int level = GetPitchLabelLevel(SemitoneHeight * LaneHeightMultiplier);
            float halfLabel = PITCH_LABEL_MIN_SPACING / 2f / LaneHeightMultiplier;
            float x = leftEdge + PITCH_LABEL_LEFT_MARGIN;

            int used = 0;
            for (int pitch = Mathf.CeilToInt(_viewRange.Min); pitch <= Mathf.FloorToInt(_viewRange.Max); pitch++)
            {
                var text = GetPitchLabelText(pitch, level);
                if (text == null)
                {
                    continue;
                }

                // Keep the whole label on the lane
                float z = GetPosForPitch(pitch);
                if (z - halfLabel < TRACK_BOTTOM || z + halfLabel > _currentTrackTop)
                {
                    continue;
                }

                var label = GetPitchLabel(used++);
                label.text = text;
                // C carries the octave: bold, so the octave lines stand out
                label.fontStyle = pitch % 12 == 0 ? FontStyles.Bold : FontStyles.Normal;
                label.transform.localPosition = new Vector3(x, 0.04f, z);
                label.gameObject.SetActive(true);
            }

            for (int i = used; i < _pitchLabels.Count; i++)
            {
                _pitchLabels[i].gameObject.SetActive(false);
            }
        }

        private TextMeshPro GetPitchLabel(int index)
        {
            while (_pitchLabels.Count <= index)
            {
                var labelObject = new GameObject("Pitch Label");
                labelObject.layer = _pitchLabelContainer.gameObject.layer;
                labelObject.transform.SetParent(_pitchLabelContainer, false);

                var label = labelObject.AddComponent<TextMeshPro>();

                // Use the lyric font and material so the labels render through the highway cameras like lyrics
                var template = _lyricContainer.LyricTextTemplate;
                if (template != null)
                {
                    label.font = template.font;
                    label.fontSharedMaterial = template.fontSharedMaterial;
                    labelObject.transform.localRotation = template.transform.localRotation;
                }
                else
                {
                    labelObject.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                }

                // Undo the taller-lane stretch (local y faces up the screen after the rotation)
                labelObject.transform.localScale = new Vector3(1f, 1f / LaneHeightMultiplier, 1f);

                label.fontSize = PITCH_LABEL_FONT_SIZE;
                label.color = PitchLabelColor;
                label.alignment = TextAlignmentOptions.MidlineLeft;
                label.textWrappingMode = TextWrappingModes.NoWrap;
                label.rectTransform.pivot = new Vector2(0f, 0.5f);
                label.rectTransform.sizeDelta = new Vector2(1f, PITCH_LABEL_MIN_SPACING);

                _pitchLabels.Add(label);
            }

            return _pitchLabels[index];
        }
    }
}
