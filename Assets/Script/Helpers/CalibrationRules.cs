using System;
using System.Collections.Generic;

namespace YARG.Helpers
{
    /// <summary>
    /// The number a calibration moves.
    /// </summary>
    public enum CalibrationTarget
    {
        /// <summary>The number of one control (its Input Calibration), on top of the sound. Nobody else moves.</summary>
        Control,

        /// <summary>The number everybody shares (Audio Calibration). Every control moves with it.</summary>
        Sound,
    }

    /// <summary>
    /// The arithmetic of calibration, in plain C# (no Unity, no game state), so it can be checked outside the game.
    /// <para>
    /// A control is judged <c>sound + own</c> milliseconds late: the sound is the Audio Calibration setting, shared by
    /// everybody, and own is that control's Input Calibration. Tapping along to the ticks measures exactly that sum for
    /// the control that tapped (how long the sound takes to come out, plus how long the press takes to come in), and
    /// nothing tells the two parts apart. So the player says which number the result goes into.
    /// </para>
    /// </summary>
    public static class CalibrationRules
    {
        /// <summary>Presses closer together than this are one tap: a fret and the strum, two pads, or the menu and
        /// the game binding of one button.</summary>
        public const double SAME_TAP_SECONDS = 0.12;

        /// <summary>A tap counts when it comes one beat after the one before it, give or take this much.</summary>
        public const double OFF_BEAT_SECONDS = 0.05;

        /// <summary>A test needs more taps in rhythm than this.</summary>
        public const int MIN_TAPS = 8;

        /// <summary>
        /// Where the result of a tap test goes.
        /// </summary>
        /// <param name="measuredMs">How late the taps were behind the ticks: what sound + own must add up to.</param>
        /// <param name="sound">The shared number now.</param>
        /// <param name="own">The own number of the control that tapped now (0 for a device without a control).</param>
        /// <returns>The two numbers afterwards. Only one of them differs from what came in.</returns>
        public static (int Sound, int Own) FromTapTest(CalibrationTarget target, int measuredMs, int sound, int own)
        {
            return target == CalibrationTarget.Sound
                // The sound changed for everybody (new speakers): the control keeps its own number, and since
                // every other control keeps theirs too, all of them move by the same amount
                ? (measuredMs - own, own)
                // Only this control: the sound stays, so nobody else moves
                : (sound, measuredMs - sound);
        }

        /// <summary>
        /// Auto calibration during a song: the timing of the one player it listened to moves by
        /// <paramref name="changeMs"/>, and nobody else's.
        /// <para>
        /// In a band the change always goes into the player's own number. Everybody in the song is listened to, so if
        /// those at 0 moved the sound instead, they would pull each other's timing back and forth.
        /// </para>
        /// <para>
        /// A player who is alone and has no own number (0) moves the sound; the controls that do have a number of their
        /// own are moved the other way, which keeps them exactly where they were.
        /// </para>
        /// </summary>
        /// <param name="owns">The own number of every control; changed in place.</param>
        /// <param name="player">The index in <paramref name="owns"/> of the control that played.</param>
        /// <param name="alone">Whether nobody else plays this song (bots do not count).</param>
        /// <returns>The shared number afterwards.</returns>
        public static int AutoStep(int changeMs, int sound, long[] owns, int player, bool alone)
        {
            if (AutoMovesOwn(owns[player], alone))
            {
                owns[player] += changeMs;
                return sound;
            }

            for (int i = 0; i < owns.Length; i++)
            {
                if (owns[i] != 0)
                {
                    owns[i] -= changeMs;
                }
            }

            return sound + changeMs;
        }

        /// <summary>
        /// Whether auto calibration changes the player's own number (else the sound).
        /// </summary>
        public static bool AutoMovesOwn(long own, bool alone) => own != 0 || !alone;

        /// <summary>
        /// How late a series of taps is behind the ticks.
        /// </summary>
        /// <param name="tapSeconds">When each press came in, in seconds since the first tick was sent out. Any order;
        /// several presses of one tap are fine.</param>
        /// <param name="secondsPerBeat">The time from one tick to the next.</param>
        /// <param name="used">How many taps the answer rests on.</param>
        /// <returns>The delay in milliseconds (the median), between a quarter of a beat early and three quarters
        /// late; <c>null</c> when there were not enough taps in rhythm.</returns>
        public static int? TapLatencyMs(IReadOnlyList<double> tapSeconds, double secondsPerBeat, out int used)
        {
            var taps = MergeSameTaps(tapSeconds);

            // Stock YARG's filter: the first two taps, and every tap that comes one beat after the tap before it
            var inRhythm = new List<double>(taps.Count);
            for (int i = 0; i < taps.Count; i++)
            {
                if (i < 2 || Math.Abs(taps[i] - (taps[i - 1] + secondsPerBeat)) <= OFF_BEAT_SECONDS)
                {
                    inRhythm.Add(taps[i]);
                }
            }

            used = inRhythm.Count;
            if (used <= MIN_TAPS)
            {
                return null;
            }

            // How far each tap is behind the tick before it. Counted from a quarter of a beat early, so that neither a
            // player who is a little ahead of the ticks nor a long delay (Bluetooth) is split over two ticks.
            var late = new List<double>(used);
            foreach (double tap in inRhythm)
            {
                double behind = tap - Math.Floor(tap / secondsPerBeat) * secondsPerBeat;
                if (behind >= secondsPerBeat * 0.75)
                {
                    behind -= secondsPerBeat;
                }

                late.Add(behind);
            }

            late.Sort();
            int mid = late.Count / 2;
            double median = late.Count % 2 != 0 ? late[mid] : (late[mid] + late[mid - 1]) / 2;
            return (int) Math.Round(median * 1000);
        }

        /// <summary>
        /// The taps in order, with the presses that belong to one tap merged into its first press.
        /// </summary>
        public static List<double> MergeSameTaps(IReadOnlyList<double> tapSeconds)
        {
            var sorted = new List<double>(tapSeconds);
            sorted.Sort();

            var taps = new List<double>(sorted.Count);
            foreach (double tap in sorted)
            {
                if (taps.Count == 0 || tap - taps[^1] > SAME_TAP_SECONDS)
                {
                    taps.Add(tap);
                }
            }

            return taps;
        }

        /// <summary>A number of milliseconds with its sign, as shown for a control's own number: +35, -12, 0.</summary>
        public static string Signed(long ms)
        {
            return ms > 0 ? "+" + ms : ms.ToString();
        }
    }
}
