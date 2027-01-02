using System;
using System.Collections.Generic;

// Plain C# (no Unity types) so the rules can be compiled and tested outside the editor: tools/recommended-tests.
namespace YARG.Practice
{
    /// <summary>What the practice log keeps, and the numbers Practice Improvement shows of it.</summary>
    public static class PracticeRules
    {
        /// <summary>
        /// A practice loop is logged for every real player (no bot, no replay, nobody sitting out) when it
        /// reached its end, or when it was cut short (restart, another section, quitting) after at least one
        /// note was hit. Nothing is logged without notes.
        /// </summary>
        public static bool ShouldLogAttempt(bool isBot, bool isReplay, bool sittingOut, int notesHit,
            int notesMissed, bool completed)
        {
            return !isBot && !isReplay && !sittingOut && notesHit + notesMissed > 0 && (completed || notesHit > 0);
        }

        /// <summary>NotesHit / (NotesHit + NotesMissed), 0 when there were no notes.</summary>
        public static float Percent(int notesHit, int notesMissed)
        {
            int total = notesHit + notesMissed;
            return total <= 0 ? 0f : (float) notesHit / total;
        }

        /// <summary>Mean of each point and up to <paramref name="window"/> − 1 before it.</summary>
        public static List<float> RollingAverage(IReadOnlyList<float> values, int window)
        {
            var result = new List<float>(values.Count);
            float sum = 0f;
            for (int i = 0; i < values.Count; i++)
            {
                sum += values[i];
                if (i >= window) sum -= values[i - window];
                result.Add(sum / Math.Min(i + 1, window));
            }

            return result;
        }

        /// <summary>"78%".</summary>
        public static string PercentText(float fraction) => (int) Math.Round(fraction * 100f) + "%";
    }
}
