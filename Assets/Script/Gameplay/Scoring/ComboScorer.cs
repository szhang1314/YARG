using System;
using System.Collections.Generic;

using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Vocals;

namespace YARG.Gameplay.Scoring
{
    public enum Judgement
    {
        Perfect,
        Early,
        Late,
        Miss
    }

    /// <summary>
    /// Combo scoring: every hit in a row raises the multiplier by 0.1x, and a hit is worth more when it is on time.
    /// </summary>
    /// <remarks>
    /// It only listens to the engine. YARG's own score and the replays stay as they are, so any game can be watched
    /// again under either scoring. Points are added up at the engine's own times, so the frame rate can only change a
    /// score where it changes the engine itself (such as the moment Star Power runs out).
    /// </remarks>
    public sealed class ComboScorer
    {
        /// <summary>A hit this close to the note (seconds) is PERFECT; anything else in the hit window is EARLY/LATE.</summary>
        public const double PERFECT_WINDOW = 0.035;

        /// <summary>The combo at which the multiplier is full (4.0x).</summary>
        public const int FULL_COMBO = 30;

        private const int PERFECT_POINTS = 100;
        private const int OFF_TIME_POINTS = 75;
        private const int HELD_POINTS_PER_BEAT = 50;
        private const int PERCUSSION_POINTS = 100;

        /// <summary>A phrase sung in full raises the multiplier as much as this many notes.</summary>
        private const int PHRASE_COMBO = 10;

        // Share of the best possible score needed for 1-5 stars, then gold
        private static readonly double[] StarShares = { 0.05, 0.12, 0.22, 0.50, 0.75, 0.95 };

        // Points are kept in exact units: notes in tenths of a point, held notes in ticks x tenths of a multiplier
        private struct Points
        {
            public long Notes;
            public long Held;

            public void Add(long notes, long held, int times = 1)
            {
                Notes += notes * times;
                Held += held * times;
            }
        }

        private struct HeldNote
        {
            public object Note;
            public uint CountedUpTo;
            public uint End;
        }

        private readonly BaseEngine _engine;
        private readonly uint _resolution;
        private readonly int _phrasePoints;

        private readonly List<HeldNote> _held = new();
        private readonly List<ProKeysNote> _slides = new();
        private readonly List<float> _offsets = new();
        private readonly int[] _counts = new int[4];

        private Points _points;
        private Points _starPowerPoints;
        private Points _bandBonus;
        private Points _bandBonusHumans;

        private int  _combo;
        private int  _hits;
        private int  _multiplied;
        private long _multiplierSum;
        private int  _nextSlide;
        private int  _reportedSlides;
        private bool _starPowerActive;

        /// <summary>
        /// How many other human players have Star Power active. Saved band scores leave bots out.
        /// </summary>
        public Func<int> OtherHumansInStarPower { private get; set; }

        public bool IsVocals { get; }

        public Judgement LastJudgement { get; private set; }

        /// <summary>How far off the last hit was, in ms as the player hears it. Negative is early.</summary>
        public double LastOffset { get; private set; }

        /// <summary>
        /// PERFECT, EARLY, LATE, MISS. For vocals: phrases sung in full, 80%, 60%, less.
        /// </summary>
        public IReadOnlyList<int> Counts => _counts;

        /// <summary>Every hit's <see cref="LastOffset"/>, without the notes of rolls, trills and slides.</summary>
        public IReadOnlyList<float> Offsets => _offsets;

        public int ExtraPresses { get; private set; }

        public double Multiplier => MultiplierTenths / 10.0;

        /// <summary>How far the multiplier has climbed, from 0 (1.0x) to 1 (4.0x).</summary>
        public float MultiplierFill => Math.Min(_combo, FULL_COMBO) / (float) FULL_COMBO;

        public bool IsMultiplierFull => _combo >= FULL_COMBO;

        public double AverageMultiplier => _multiplied == 0 ? 1.0 : _multiplierSum / (10.0 * _multiplied);

        public int NotePoints => (int) (_points.Notes / 10);
        public int HeldPoints => HeldToPoints(_points);
        public int StarPowerPoints => ToPoints(_starPowerPoints);
        public int BonusPoints => _engine.BaseStats.SoloBonuses + _engine.BaseStats.CodaBonuses;

        public int Score => NotePoints + HeldPoints + StarPowerPoints + BonusPoints;

        /// <summary>Extra band points for playing while others have Star Power active. Not part of <see cref="Score"/>.</summary>
        public int BandBonus => ToPoints(_bandBonus);

        /// <inheritdoc cref="BandBonus"/>
        public int BandBonusHumans => ToPoints(_bandBonusHumans);

        /// <summary>Every note PERFECT, held to the end, never a break, without Star Power.</summary>
        public int BestPossible { get; }

        public int[] StarCutoffs { get; }

        public float Stars => StarsFor(Score, StarCutoffs);

        /// <summary>
        /// The average worth of a note so far: PERFECT 100%, EARLY and LATE 75%, MISS 0%.
        /// Vocals keep YARG's percentage, the share that was sung in tune.
        /// </summary>
        public double Percent
        {
            get
            {
                if (IsVocals)
                {
                    return _engine.BaseStats.Percent;
                }

                int judged = _hits + _counts[(int) Judgement.Miss];
                int perfect = _counts[(int) Judgement.Perfect];
                return judged == 0
                    ? 1.0
                    : (perfect * PERFECT_POINTS + (_hits - perfect) * OFF_TIME_POINTS) / (100.0 * judged);
            }
        }

        /// <summary>A share as it is shown, in tenths of a percent. Rounded down: only a flawless one reads 100%.</summary>
        public static int PercentTenths(double share) => (int) Math.Floor(share * 1000 + 1e-4);

        private int MultiplierTenths => TenthsAt(_combo);

        private static int TenthsAt(int combo) => 10 + Math.Min(combo, FULL_COMBO);

        private ComboScorer(BaseEngine engine, uint resolution, Difficulty difficulty, long perfectRun)
        {
            _engine = engine;
            _resolution = resolution;
            _phrasePoints = PhrasePoints(difficulty);
            IsVocals = engine is VocalsEngine;

            // Solo bonuses are YARG's own. The ending bonus is left out, as in YARG: it cannot be known beforehand
            BestPossible = (int) perfectRun + engine.BaseStats.MaxSoloBonusPoints;
            StarCutoffs = Array.ConvertAll(StarShares, share => (int) Math.Floor(BestPossible * share));
        }

        /// <summary>
        /// Starts scoring an engine, ahead of everything that already listens to it. Must be done again when a player
        /// gets a new engine (practice sections).
        /// </summary>
        /// <returns><c>null</c> for an instrument that has no combo scoring.</returns>
        public static ComboScorer Attach<TNote>(BaseEngine engine, List<TNote> notes, uint resolution,
            Difficulty difficulty) where TNote : Note<TNote>
        {
            // A guitar chord is hit and held as one note. Drums raise the combo for every note of it, keys once,
            // and both report (and hold) every note on its own
            long perfectRun = engine switch
            {
                GuitarEngine => PerfectRun(notes, resolution, comboPerNote: false, heldAsOne: true),
                DrumsEngine  => PerfectRun(notes, resolution, comboPerNote: true, heldAsOne: false),
                KeysEngine<GuitarNote> or KeysEngine<ProKeysNote>
                    => PerfectRun(notes, resolution, comboPerNote: false, heldAsOne: false),
                VocalsEngine => PerfectSinging(notes as List<VocalNote>, PhrasePoints(difficulty)),
                _ => -1
            };

            if (perfectRun < 0)
            {
                return null;
            }

            var scorer = new ComboScorer(engine, resolution, difficulty, perfectRun);
            engine.OnStarPowerStatus = scorer.OnStarPowerStatus + engine.OnStarPowerStatus;

            switch (engine)
            {
                case GuitarEngine guitar:
                    scorer.Listen(guitar, wholeChord: true);
                    guitar.OnOverstrum = scorer.OnExtraPress + guitar.OnOverstrum;
                    break;
                case DrumsEngine drums:
                    scorer.Listen(drums, wholeChord: false);
                    drums.OnOverhit = scorer.OnExtraPress + drums.OnOverhit;
                    break;
                case KeysEngine<GuitarNote> keys:
                    scorer.ListenToKeys(keys, note => (int) note.FiveLaneKeysAction);
                    break;
                case KeysEngine<ProKeysNote> proKeys:
                    scorer.ListenToKeys(proKeys, note => note.Key);
                    scorer.FindSlides(notes as List<ProKeysNote>);
                    break;
                case VocalsEngine vocals:
                    vocals.OnPhraseHit = scorer.OnPhrase + vocals.OnPhraseHit;
                    vocals.OnNoteHit = scorer.OnVocalNoteHit + vocals.OnNoteHit;
                    break;
            }

            return scorer;
        }

        private void FindSlides(List<ProKeysNote> chords)
        {
            foreach (var chord in chords)
            {
                foreach (var note in chord.AllNotes)
                {
                    if (note.IsGlissando && !note.IsBigRockEnding)
                    {
                        _slides.Add(note);
                    }
                }
            }
        }

        private void ListenToKeys<TNote>(KeysEngine<TNote> engine, Func<TNote, int> keyOf) where TNote : Note<TNote>
        {
            // A chord is reported when its last key goes down or, if one never does, when the engine stops waiting for
            // it. Each of its keys is judged by when it was pressed
            var pressTimes = new double[engine.GetKeyPressTimes().Length];
            KeysEngine<TNote>.KeyStateChangeEvent onKey = (key, isDown) =>
            {
                if (isDown)
                {
                    pressTimes[key] = engine.GetKeyPressTimes()[key];
                }
            };

            engine.OnKeyStateChange = onKey + engine.OnKeyStateChange;
            engine.OnOverhit = OnExtraKey + engine.OnOverhit;
            Listen(engine, wholeChord: false,
                note => note.ParentOrSelf.IsChord ? pressTimes[keyOf(note)] : engine.CurrentTime);
        }

        private void Listen<TNote, TParams, TStats>(BaseEngine<TNote, TParams, TStats> engine, bool wholeChord,
            Func<TNote, double> hitTimeOf = null)
            where TNote : Note<TNote>
            where TParams : BaseEngineParameters
            where TStats : BaseStats, new()
        {
            BaseEngine<TNote, TParams, TStats>.NoteHitEvent onHit = (_, note) =>
            {
                // After the first note of a roll, trill or slide any press will do, and the game fills in the rest
                bool isSlide = note is ProKeysNote { IsGlissando: true };
                bool untimed = isSlide
                    ? note is ProKeysNote { IsGlissandoStart: false }
                    : note.IsLane && !note.IsLaneStart && engine.BaseParameters.EnableLanes;
                if (isSlide)
                {
                    _reportedSlides++;
                }

                OnNoteHit((hitTimeOf?.Invoke(note) ?? engine.CurrentTime) - note.Time, untimed,
                    wholeChord ? 1 + note.ChildNotes.Count : 1);
            };
            BaseEngine<TNote, TParams, TStats>.NoteMissedEvent onMissed = (_, _) => OnNoteMissed();
            BaseEngine<TNote, TParams, TStats>.SustainStartEvent onHeld = note =>
                _held.Add(new HeldNote { Note = note, CountedUpTo = note.Tick, End = note.TickEnd });
            BaseEngine<TNote, TParams, TStats>.SustainEndEvent onReleased = (note, _, finished) =>
                OnReleased(note, finished);

            engine.OnNoteHit = onHit + engine.OnNoteHit;
            engine.OnNoteMissed = onMissed + engine.OnNoteMissed;
            engine.OnSustainStart = onHeld + engine.OnSustainStart;
            engine.OnSustainEnd = onReleased + engine.OnSustainEnd;
        }

        /// <summary>
        /// Must be called whenever the engine is reset, before it runs again.
        /// </summary>
        public void Reset()
        {
            _held.Clear();
            _offsets.Clear();
            Array.Clear(_counts, 0, _counts.Length);

            _points = default;
            _starPowerPoints = default;
            _bandBonus = default;
            _bandBonusHumans = default;

            _combo = 0;
            _hits = 0;
            _multiplied = 0;
            _multiplierSum = 0;
            _nextSlide = 0;
            _reportedSlides = 0;
            _starPowerActive = false;

            LastJudgement = Judgement.Perfect;
            LastOffset = 0;
            ExtraPresses = 0;
        }

        /// <summary>
        /// Brings notes that are being held up to date. Call once per frame, after the engine's update.
        /// </summary>
        public void Update()
        {
            CountHeldNotes();
            if (!IsVocals)
            {
                CountUnreportedHits(_engine.BaseStats.NotesHit);
            }
        }

        private void OnNoteHit(double offset, bool untimed, int gems)
        {
            var stats = _engine.BaseStats;

            CountHeldNotes();
            CountUnreportedHits(stats.NotesHit - 1);
            _combo = stats.Combo;

            var judgement = Judgement.Perfect;
            LastOffset = 0;

            if (!untimed)
            {
                // Hit windows grow with the song speed, so this does too
                offset /= _engine.BaseParameters.SongSpeed;
                if (Math.Abs(offset) > PERFECT_WINDOW)
                {
                    judgement = offset < 0 ? Judgement.Early : Judgement.Late;
                }

                LastOffset = offset * 1000;
                _offsets.Add((float) LastOffset);
            }

            CountHit(judgement, gems);
        }

        private void CountHit(Judgement judgement, int gems)
        {
            LastJudgement = judgement;
            _counts[(int) judgement]++;
            _hits++;

            AddMultiplied((judgement == Judgement.Perfect ? PERFECT_POINTS : OFF_TIME_POINTS) * gems);
        }

        private void CountUnreportedHits(int engineHits)
        {
            // Notes under a drum fill are counted as hit without an event when the fill is not used for Star Power
            while (_hits < engineHits)
            {
                _combo++;
                CountHit(Judgement.Perfect, 1);
            }

            // So are the notes of a slide on Pro Keys that the player skipped, but not even the engine counts those
            for (; _nextSlide < _slides.Count; _nextSlide++)
            {
                var note = _slides[_nextSlide];
                if (!note.WasHit && !note.WasMissed)
                {
                    break;
                }

                if (note.WasHit && --_reportedSlides < 0)
                {
                    _reportedSlides = 0;
                    CountHit(Judgement.Perfect, 1);
                }
            }
        }

        private void OnNoteMissed()
        {
            CountHeldNotes();
            CountUnreportedHits(_engine.BaseStats.NotesHit);

            LastJudgement = Judgement.Miss;
            _counts[(int) Judgement.Miss]++;

            // Not always 0: a keys chord with some keys hit starts the next combo
            _combo = _engine.BaseStats.Combo;
        }

        private void OnExtraKey(int key) => OnExtraPress();

        private void OnExtraPress()
        {
            CountHeldNotes();
            CountUnreportedHits(_engine.BaseStats.NotesHit);

            ExtraPresses++;
            _combo = _engine.BaseStats.Combo;
        }

        private void OnPhrase(double share, bool full, bool isLast)
        {
            // Engine presets can ask for 0% of a phrase
            if (double.IsNaN(share))
            {
                share = 1;
            }
            _combo = _engine.BaseStats.Combo * PHRASE_COMBO;
            _counts[share >= 1 ? 0 : share >= 0.8 ? 1 : share >= 0.6 ? 2 : 3]++;

            AddMultiplied((int) Math.Round(_phrasePoints * Math.Clamp(share, 0, 1)));
        }

        private void OnVocalNoteHit(int index, VocalNote note)
        {
            // Phrases are reported here too, but without how much of them was sung
            if (note.IsPercussion)
            {
                AddPoints(PERCUSSION_POINTS * MultiplierTenths, 0);
            }
        }

        private void OnStarPowerStatus(bool active)
        {
            CountHeldNotes();
            _starPowerActive = active;
        }

        private void OnReleased(object note, bool finished)
        {
            CountHeldNotes();

            int index = _held.FindIndex(held => ReferenceEquals(held.Note, note));
            if (index < 0)
            {
                return;
            }

            // Letting go just before the end still counts as held to the end
            var released = _held[index];
            if (finished && released.CountedUpTo < released.End)
            {
                AddPoints(0, (long) (released.End - released.CountedUpTo) * MultiplierTenths);
            }

            _held.RemoveAt(index);
        }

        private void CountHeldNotes()
        {
            for (int i = 0; i < _held.Count; i++)
            {
                var held = _held[i];

                uint now = Math.Min(_engine.CurrentTick, held.End);
                if (now <= held.CountedUpTo)
                {
                    continue;
                }

                AddPoints(0, (long) (now - held.CountedUpTo) * MultiplierTenths);
                held.CountedUpTo = now;
                _held[i] = held;
            }
        }

        private void AddMultiplied(int points)
        {
            _multiplied++;
            _multiplierSum += MultiplierTenths;
            AddPoints((long) points * MultiplierTenths, 0);
        }

        private void AddPoints(long notes, long held)
        {
            _points.Add(notes, held);
            if (_starPowerActive)
            {
                _starPowerPoints.Add(notes, held);
            }

            // Same rule as YARG: twice the points for each player with Star Power, minus the player's own share
            int own = _starPowerActive ? 2 : 1;
            _bandBonus.Add(notes, held, Math.Max(0, _engine.BaseStats.BandMultiplier - own));
            if (OtherHumansInStarPower != null)
            {
                int humans = OtherHumansInStarPower() + (_starPowerActive ? 1 : 0);
                _bandBonusHumans.Add(notes, held, Math.Max(1, 2 * humans) - own);
            }
        }

        private int ToPoints(in Points points) => (int) (points.Notes / 10) + HeldToPoints(points);

        private int HeldToPoints(in Points points) =>
            (int) (points.Held * HELD_POINTS_PER_BEAT / (10L * _resolution));

        public static float StarsFor(int score, int[] cutoffs)
        {
            int stars = 0;
            while (stars < cutoffs.Length && score > cutoffs[stars])
            {
                stars++;
            }

            if (stars == cutoffs.Length)
            {
                return stars;
            }

            int from = stars > 0 ? cutoffs[stars - 1] : 0;
            return stars + (score - from) / (float) Math.Max(1, cutoffs[stars] - from);
        }

        private static int PhrasePoints(Difficulty difficulty) => difficulty switch
        {
            Difficulty.Beginner => 500,
            Difficulty.Easy     => 750,
            Difficulty.Medium   => 1000,
            Difficulty.Hard     => 1250,
            _                   => 1500
        };

        private static long PerfectSinging(List<VocalNote> phrases, int phrasePoints)
        {
            long tenths = 0;
            int combo = 0;
            foreach (var phrase in phrases)
            {
                // Same phrases that YARG counts towards the stars
                if (phrase.ChildNotes.Count == 0 || phrase.IsPercussionPhrase)
                {
                    continue;
                }

                combo += PHRASE_COMBO;
                tenths += (long) phrasePoints * TenthsAt(combo);
            }

            return tenths / 10;
        }

        private static long PerfectRun<TNote>(List<TNote> notes, uint resolution, bool comboPerNote, bool heldAsOne)
            where TNote : Note<TNote>
        {
            var held = new List<(uint From, uint End)>();
            var points = new Points();
            int combo = 0;

            void CountHeldUpTo(uint tick)
            {
                for (int i = held.Count - 1; i >= 0; i--)
                {
                    var (from, end) = held[i];
                    uint now = Math.Min(tick, end);
                    points.Add(0, (long) (now - from) * TenthsAt(combo));

                    if (now == end)
                    {
                        held.RemoveAt(i);
                    }
                    else
                    {
                        held[i] = (now, end);
                    }
                }
            }

            foreach (var chord in notes)
            {
                // These only fill the ending bonus
                if (chord.IsBigRockEnding)
                {
                    continue;
                }

                CountHeldUpTo(chord.Tick);

                combo++;
                foreach (var note in chord.AllNotes)
                {
                    if (comboPerNote && note.IsChild)
                    {
                        combo++;
                    }

                    points.Add((long) PERFECT_POINTS * TenthsAt(combo), 0);

                    // Notes of a chord that end at different times are held on their own
                    bool ownLength = note.IsParent || !heldAsOne || chord is GuitarNote { IsDisjoint: true };
                    if (note.TickLength > 0 && ownLength)
                    {
                        held.Add((note.Tick, note.TickEnd));
                    }
                }
            }

            CountHeldUpTo(uint.MaxValue);
            return points.Notes / 10 + points.Held * HELD_POINTS_PER_BEAT / (10L * resolution);
        }
    }
}
