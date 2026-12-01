using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;

namespace YARG.Menu.PitchPractice
{
    public enum PitchExerciseType
    {
        RandomNotes,
        ScaleWalk,
        Intervals,
    }

    /// <summary>
    /// Target generation and the scoring maths of the pitch practice mode. Pure logic, no Unity objects.
    /// The scoring mirrors <c>YargVocalsEngine.CanVocalNoteBeHit</c> exactly, so a note cleared here is
    /// a note that would score the same way in a song.
    /// </summary>
    public static class PitchPracticeExercise
    {
        /// <summary>The difficulties offered. Beginner is left out: its window (6 semitones) accepts any pitch.</summary>
        public static readonly Difficulty[] Difficulties =
        {
            Difficulty.Easy, Difficulty.Medium, Difficulty.Hard, Difficulty.Expert
        };

        /// <summary>Preset ranges for random notes, as inclusive MIDI note ranges.</summary>
        public static readonly (string Key, int Low, int High)[] RandomRanges =
        {
            ("Low", 43, 55),  // G2..G3
            ("Mid", 48, 64),  // C3..E4
            ("High", 57, 72), // A3..C5
            ("Wide", 43, 72), // G2..C5
        };

        /// <summary>Semitones from the root for each interval exercise, with its localization key.</summary>
        public static readonly (string Key, int Semitones)[] Intervals =
        {
            ("MinorSecond", 1), ("MajorSecond", 2), ("MinorThird", 3), ("MajorThird", 4),
            ("PerfectFourth", 5), ("Tritone", 6), ("PerfectFifth", 7), ("MinorSixth", 8),
            ("MajorSixth", 9), ("MinorSeventh", 10), ("MajorSeventh", 11), ("Octave", 12),
        };

        public static readonly int[] NoteCounts = { 8, 12, 16, 24 };

        public static readonly float[] HoldSeconds = { 0.5f, 1.0f, 1.5f, 2.0f, 3.0f };

        public const int MIN_ROOT = 40; // E2
        public const int MAX_ROOT = 72; // C5

        private static readonly int[] MajorScale = { 0, 2, 4, 5, 7, 9, 11, 12 };

        private static readonly string[] SharpNames =
        {
            "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"
        };

        /// <summary>Note name with octave, C4 = MIDI 60 (the same convention as the lane's pitch labels).</summary>
        public static string NoteName(int midi)
        {
            int pitchClass = ((midi % 12) + 12) % 12;
            int octave = Mathf.FloorToInt(midi / 12f) - 1;
            return SharpNames[pitchClass] + octave;
        }

        /// <summary>
        /// Builds the list of target notes.
        /// Random: <paramref name="count"/> notes in the range, never the same note twice in a row.
        /// Scale walk: the major scale up from the root and back down (15 notes).
        /// Intervals: root, root + interval, alternating, <paramref name="count"/> notes in total.
        /// </summary>
        public static List<int> BuildTargets(PitchExerciseType type, int rangeIndex, int root, int intervalIndex,
            int count, System.Random random)
        {
            var targets = new List<int>();
            switch (type)
            {
                case PitchExerciseType.RandomNotes:
                {
                    var (_, low, high) = RandomRanges[rangeIndex];
                    int last = -1;
                    for (int i = 0; i < count; i++)
                    {
                        int note;
                        do
                        {
                            note = random.Next(low, high + 1);
                        } while (note == last);

                        targets.Add(note);
                        last = note;
                    }
                    break;
                }
                case PitchExerciseType.ScaleWalk:
                {
                    foreach (int step in MajorScale)
                    {
                        targets.Add(root + step);
                    }

                    for (int i = MajorScale.Length - 2; i >= 0; i--)
                    {
                        targets.Add(root + MajorScale[i]);
                    }
                    break;
                }
                case PitchExerciseType.Intervals:
                {
                    int interval = Intervals[intervalIndex].Semitones;
                    for (int i = 0; i < count; i++)
                    {
                        targets.Add(i % 2 == 0 ? root : root + interval);
                    }
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(type), type, null);
            }

            return targets;
        }

        /// <summary>
        /// The pitch window of the player's engine preset at a difficulty, built through the preset's own
        /// <c>Create</c> so custom presets and any future formula changes are respected.
        /// </summary>
        public static (float Window, float WindowPerfect) GetPitchWindow(EnginePreset preset, Difficulty difficulty)
        {
            var parameters = preset.Vocals.Create(Array.Empty<float>(), Array.Empty<float>(), difficulty,
                MicDevice.UPDATES_PER_SECOND, false);
            return (parameters.PitchWindow, parameters.PitchWindowPerfect);
        }

        /// <summary>
        /// Signed distance from the target to the sung pitch with the octave ignored, in [-6, 6) semitones.
        /// Its absolute value is the engine's <c>min(mod(sang - target, 12), mod(target - sang, 12))</c>.
        /// </summary>
        public static float SignedDistanceIgnoringOctave(float sang, float target)
        {
            return Mod(sang - target + 6f, 12f) - 6f;
        }

        /// <summary>The sung pitch moved into the octave closest to the target.</summary>
        public static float FoldToTarget(float sang, float target)
        {
            return target + SignedDistanceIgnoringOctave(sang, target);
        }

        /// <summary>
        /// Credit for one mic update, exactly as <c>YargVocalsEngine</c> awards it: 1 inside the perfect window,
        /// 0 outside the window, and a linear ramp in between.
        /// </summary>
        public static float GetCredit(float absDistance, float window, float windowPerfect)
        {
            if (absDistance <= windowPerfect)
            {
                return 1f;
            }

            if (absDistance > window)
            {
                return 0f;
            }

            // Same as YargMath.InverseLerpF(window, windowPerfect, distance)
            return (absDistance - window) / (windowPerfect - window);
        }

        private static float Mod(float a, float b)
        {
            float remainder = a % b;
            return remainder < 0f ? remainder + b : remainder;
        }
    }
}
