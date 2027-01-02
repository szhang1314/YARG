using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Helpers;

namespace YARG.CalibrationTests
{
    /// <summary>
    /// Checks the arithmetic of calibration (Assets/Script/Helpers/CalibrationRules.cs) without Unity:
    /// <c>dotnet run</c> in this folder. Exit code 0 = every check passed.
    /// </summary>
    internal static class Program
    {
        private const double BEAT = 60.0 / 80.0;

        private static int _passed;
        private static int _failed;

        private static int Main()
        {
            TapTestRule();
            NewSpeakers();
            AutoCalibration();
            AutoCalibrationConverges();
            TapSeries();
            TapSeriesAgainstStock();
            Formatting();

            Console.WriteLine();
            Console.WriteLine($"{_passed} passed, {_failed} failed");
            return _failed == 0 ? 0 : 1;
        }

        private static void Check(bool ok, string what)
        {
            if (ok)
            {
                _passed++;
            }
            else
            {
                _failed++;
                Console.WriteLine("FAILED: " + what);
            }
        }

        private static void Section(string name) => Console.WriteLine("== " + name);

        // ---------------------------------------------------------------------------------------------------------

        private static void TapTestRule()
        {
            Section("Tap test: one number moves, and the control that tapped ends up where it was measured");

            foreach (int sound in new[] { 0, 198, -20 })
            foreach (int own in new[] { 0, 35, -12 })
            foreach (int measured in new[] { -30, 0, 60, 233, 410 })
            {
                var (s1, o1) = CalibrationRules.FromTapTest(CalibrationTarget.Control, measured, sound, own);
                Check(s1 == sound, $"control: the sound stays ({sound}/{own}/{measured})");
                Check(s1 + o1 == measured, $"control: sound + own is what was measured ({sound}/{own}/{measured})");

                var (s2, o2) = CalibrationRules.FromTapTest(CalibrationTarget.Sound, measured, sound, own);
                Check(o2 == own, $"sound: the control keeps its own number ({sound}/{own}/{measured})");
                Check(s2 + o2 == measured, $"sound: sound + own is what was measured ({sound}/{own}/{measured})");
            }

            // Everybody else. Their own numbers are never written, so their timing is the sound plus what they had.
            int[] others = { 0, 35, -12, 80 };
            {
                var (sound, _) = CalibrationRules.FromTapTest(CalibrationTarget.Control, 260, 198, 10);
                Check(others.All(o => sound + o == 198 + o), "control: nobody else's timing changes");
            }
            {
                var (sound, own) = CalibrationRules.FromTapTest(CalibrationTarget.Sound, 260, 198, 10);
                int moved = (sound + own) - (198 + 10);
                Check(moved == 52, "sound: the control that tapped moves by what was off (52)");
                Check(others.All(o => (sound + o) - (198 + o) == moved), "sound: everybody moves by the same amount");
            }

            // A keyboard nobody plays on has no number of its own: it is measured as it is
            {
                var (sound, own) = CalibrationRules.FromTapTest(CalibrationTarget.Sound, 210, 198, 0);
                Check(sound == 210 && own == 0, "sound on a device without a control");
            }
        }

        private static void NewSpeakers()
        {
            Section("A kit calibrated once stays right when the speakers change");

            // What a tap test really measures: the delay of the sound plus the delay of the instrument
            const int oldSpeakers = 180, newSpeakers = 240, guitarLag = 18, kitLag = 53;

            // First the sound, on the guitar; then the kit by itself
            var (sound, guitarOwn) = CalibrationRules.FromTapTest(CalibrationTarget.Sound, oldSpeakers + guitarLag, 0, 0);
            var (sound2, kitOwn) = CalibrationRules.FromTapTest(CalibrationTarget.Control, oldSpeakers + kitLag, sound, 0);
            Check(sound == 198 && sound2 == 198 && guitarOwn == 0, "the sound is what the guitar measured");
            Check(kitOwn == kitLag - guitarLag, "the kit's own number is how much later it is than the guitar (35)");
            Check(sound + kitOwn == oldSpeakers + kitLag, "the kit is judged where it was measured");

            // New speakers: only the sound is measured again, on the guitar
            var (sound3, guitarOwn3) =
                CalibrationRules.FromTapTest(CalibrationTarget.Sound, newSpeakers + guitarLag, sound, guitarOwn);
            Check(sound3 == 258 && guitarOwn3 == 0, "the sound follows the new speakers");
            Check(sound3 + kitOwn == newSpeakers + kitLag, "the kit is right again without a test of its own");

            // The same measured on the kit instead
            var (sound4, kitOwn4) =
                CalibrationRules.FromTapTest(CalibrationTarget.Sound, newSpeakers + kitLag, sound, kitOwn);
            Check(sound4 == 258 && kitOwn4 == kitOwn, "measuring the sound on the kit gives the same sound");
            Check(sound4 + guitarOwn == newSpeakers + guitarLag, "and the guitar is right as well");
        }

        private static void AutoCalibration()
        {
            Section("Auto calibration: only the player it listened to moves");

            // 0 guitar (follows the sound), 1 kit (own), 2 second guitar (follows), 3 keys (own)
            long[] before = { 0, 35, 0, -12 };
            const int sound = 198;

            {
                var owns = (long[]) before.Clone();
                int after = CalibrationRules.AutoStep(9, sound, owns, player: 1, alone: true);
                Check(after == sound, "a control with its own number: the sound stays");
                Check(owns[1] == 44, "a control with its own number takes the change");
                Check(owns[0] == 0 && owns[2] == 0 && owns[3] == -12, "and nobody else is touched");
            }
            {
                var owns = (long[]) before.Clone();
                int after = CalibrationRules.AutoStep(9, sound, owns, player: 0, alone: true);
                Check(after == 207, "alone, a control that follows the sound: the sound takes the change");
                Check(after + owns[0] == sound + before[0] + 9, "the player moves by the change");
                Check(after + owns[2] == sound + before[2] + 9, "another control that follows the sound moves along");
                Check(after + owns[1] == sound + before[1], "the kit stays exactly where it was");
                Check(after + owns[3] == sound + before[3], "the keys stay exactly where they were");
            }
            {
                var owns = (long[]) before.Clone();
                int after = CalibrationRules.AutoStep(-7, sound, owns, player: 2, alone: true);
                Check(after == 191 && owns[1] == 42 && owns[3] == -5, "the same the other way round");
            }
            {
                // A step that brings an own number to 0: from then on the control follows the sound
                long[] owns = { 0, 5 };
                int after = CalibrationRules.AutoStep(-5, sound, owns, player: 1, alone: true);
                Check(after == sound && owns[1] == 0, "an own number can come back to 0");
                after = CalibrationRules.AutoStep(4, after, owns, player: 1, alone: true);
                Check(after == 202 && owns[1] == 0, "and at 0 it moves the sound");
            }

            // In a band everybody is listened to: a change may reach nobody but the player it was measured on
            for (int player = 0; player < before.Length; player++)
            {
                var owns = (long[]) before.Clone();
                int after = CalibrationRules.AutoStep(9, sound, owns, player, alone: false);
                for (int other = 0; other < before.Length; other++)
                {
                    long moved = after + owns[other] - (sound + before[other]);
                    Check(moved == (other == player ? 9 : 0), $"band, player {player} changes: player {other} moved {moved}");
                }
            }
        }

        private static void AutoCalibrationConverges()
        {
            Section("Auto calibration: a band settles, everybody on their own right value");

            // The right timing of each control (sound + own), and where they start. The two guitars both start at 0 and
            // need different numbers: with one shared number between them they would never settle
            int[] right = { 228, 293, 258, 246 };
            long[] owns = { 0, 35, 0, -12 };
            const int sound = 198;

            // AutoCalibrator applies half of the measured error every 20 notes; the players take turns
            for (int round = 0; round < 12; round++)
            {
                for (int player = 0; player < owns.Length; player++)
                {
                    int error = right[player] - (sound + (int) owns[player]);
                    int step = (int) Math.Round(error * 0.5);
                    if (Math.Abs(error) <= 5)
                    {
                        continue;
                    }

                    int after = CalibrationRules.AutoStep(step, sound, owns, player, alone: false);
                    Check(after == sound, $"round {round}, player {player}: the sound stays");
                }
            }

            for (int player = 0; player < owns.Length; player++)
            {
                int error = right[player] - (sound + (int) owns[player]);
                Check(Math.Abs(error) <= 5, $"player {player} is within 5 ms of right (off by {error})");
            }

        }

        // ---------------------------------------------------------------------------------------------------------

        /// <summary>Taps one per beat, each <paramref name="lateMs"/> behind its tick.</summary>
        private static List<double> Taps(int lateMs, int count = 18, int firstBeat = 1, Func<int, double> wobble = null)
        {
            var taps = new List<double>();
            for (int i = 0; i < count; i++)
            {
                taps.Add((firstBeat + i) * BEAT + lateMs / 1000.0 + (wobble?.Invoke(i) ?? 0));
            }

            return taps;
        }

        // A fixed scatter of +-25 ms, the same on every run
        private static double Scatter(int i) => ((i * 7919) % 51 - 25) / 1000.0;

        private static void TapSeries()
        {
            Section("Tap series: how late the taps are");

            foreach (int late in new[] { -60, -25, 0, 35, 120, 198, 250, 300, 370, 400, 450, 520 })
            {
                int? clean = CalibrationRules.TapLatencyMs(Taps(late), BEAT, out int used);
                Check(clean == late && used == 18, $"taps exactly {late} ms late give {late} (got {clean}, {used} taps)");

                int? human = CalibrationRules.TapLatencyMs(Taps(late, wobble: Scatter), BEAT, out _);
                Check(human is { } h && Math.Abs(h - late) <= 8, $"with a human scatter of 25 ms, {late} is still found (got {human})");
            }

            // One tap that comes in as two or three presses
            foreach (double gap in new[] { 0.0, 0.004, 0.03, 0.08, 0.11 })
            {
                var taps = Taps(198, wobble: Scatter);
                var doubled = taps.SelectMany(t => new[] { t, t + gap, t + gap / 2 }).ToList();
                int? single = CalibrationRules.TapLatencyMs(taps, BEAT, out int usedSingle);
                int? twice = CalibrationRules.TapLatencyMs(doubled, BEAT, out int usedTwice);
                Check(single == twice && usedSingle == usedTwice,
                    $"presses {gap * 1000:0} ms apart are one tap (got {twice} from {usedTwice}, alone {single} from {usedSingle})");
            }

            Check(CalibrationRules.MergeSameTaps(new[] { 1.0, 1.05, 1.11, 1.2, 1.75 }).SequenceEqual(new[] { 1.0, 1.2, 1.75 }),
                "presses are merged into the first one of each tap");

            {
                // Missed beats and taps that are not on the beat at all
                var taps = Taps(198, count: 20, wobble: Scatter);
                taps.RemoveAt(11);
                taps.RemoveAt(5);
                taps.Add(4 * BEAT + 0.55);
                taps.Add(9 * BEAT + 0.48);
                int? latency = CalibrationRules.TapLatencyMs(taps, BEAT, out int used);
                Check(latency is { } l && Math.Abs(l - 198) <= 10, $"missed and stray taps do not spoil it (got {latency} from {used})");
            }
            {
                var taps = Taps(198);
                taps.Reverse();
                Check(CalibrationRules.TapLatencyMs(taps, BEAT, out _) == 198, "the order the presses come in does not matter");
            }
            {
                Check(CalibrationRules.TapLatencyMs(Taps(198, count: 8), BEAT, out int used) is null && used == 8,
                    "8 taps are too few");
                Check(CalibrationRules.TapLatencyMs(Taps(198, count: 9), BEAT, out _) == 198, "9 taps are enough");
                Check(CalibrationRules.TapLatencyMs(new List<double>(), BEAT, out used) is null && used == 0, "no taps at all");

                // Taps at another speed than the ticks (0.66 s, 0.66 s, 0.51 s apart instead of 0.75 s)
                var wild = Enumerable.Range(0, 18).Select(i => i * 0.61 + (i % 3) * 0.05).ToList();
                Check(CalibrationRules.TapLatencyMs(wild, BEAT, out used) is null && used == 2,
                    $"taps out of rhythm give no result ({used} counted)");
            }
        }

        /// <summary>
        /// Stock YARG 0.15's Calibrator.CalculateAudioLatency, copied: the new code must give the same number wherever
        /// stock was right (a delay between 0 and half a beat, one press per tap).
        /// </summary>
        private static int? StockLatencyMs(List<double> times)
        {
            const float SECONDS_PER_BEAT = 1f / 80f * 60f;
            const float DROP_THRESH = 0.05f;
            times = new List<double>(times);

            for (int i = times.Count - 1; i > 1; i--)
            {
                if (Math.Abs(times[i] - (times[i - 1] + SECONDS_PER_BEAT)) > DROP_THRESH)
                {
                    times.RemoveAt(i);
                }
            }

            if (times.Count <= 8)
            {
                return null;
            }

            var diffs = new List<double>();
            for (int i = 0; i < times.Count; i++)
            {
                double diff = Math.Abs(times[i] - SECONDS_PER_BEAT * i);
                for (int j = 1;; j++)
                {
                    double newDiff = Math.Abs(times[i] - SECONDS_PER_BEAT * (i + j));
                    if (newDiff < diff) diff = newDiff; else break;
                }

                for (int j = 1;; j++)
                {
                    double newDiff = Math.Abs(times[i] - SECONDS_PER_BEAT * (i - j));
                    if (newDiff < diff) diff = newDiff; else break;
                }

                diffs.Add(diff);
            }

            diffs.Sort();
            int mid = diffs.Count / 2;
            double median = diffs.Count % 2 != 0 ? diffs[mid] : (diffs[mid] + diffs[mid - 1]) / 2f;
            return (int) Math.Round(median * 1000);
        }

        private static void TapSeriesAgainstStock()
        {
            Section("Tap series: the same number as stock YARG where stock was right");

            int same = 0, compared = 0;
            foreach (int late in new[] { 40, 80, 120, 160, 198, 240, 280, 320 })
            foreach (int count in new[] { 12, 16, 19 })
            foreach (bool human in new[] { false, true })
            {
                var taps = Taps(late, count, wobble: human ? Scatter : null);
                if (human)
                {
                    taps.RemoveAt(count / 2);
                }

                compared++;
                int? stock = StockLatencyMs(taps);
                int? ours = CalibrationRules.TapLatencyMs(taps, BEAT, out _);
                if (stock == ours)
                {
                    same++;
                }
                else
                {
                    Console.WriteLine($"   differs at {late} ms, {count} taps, human {human}: stock {stock}, ours {ours}");
                }
            }

            Check(same == compared, $"{same} of {compared} series give stock's number");

            // Where stock was wrong: ahead of the tick it turned the sign around, past half a beat it folded back
            Check(StockLatencyMs(Taps(-25)) == 25 && CalibrationRules.TapLatencyMs(Taps(-25), BEAT, out _) == -25,
                "25 ms early is -25 (stock said +25)");
            Check(StockLatencyMs(Taps(450)) == 300 && CalibrationRules.TapLatencyMs(Taps(450), BEAT, out _) == 450,
                "450 ms late is 450 (stock said 300)");
        }

        private static void Formatting()
        {
            Section("Numbers as shown");
            Check(CalibrationRules.Signed(35) == "+35" && CalibrationRules.Signed(-12) == "-12" && CalibrationRules.Signed(0) == "0",
                "an own number carries its sign");
        }
    }
}
