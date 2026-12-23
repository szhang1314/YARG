using System;
using System.Collections.Generic;
using YARG.Core.Logging;
using YARG.Core.Song;

namespace YARG.Profiles
{
    /// <summary>
    /// Pick attribution (QoL): Quickplay arms a pick for its picking profile (the Profile control's Who) when a
    /// song, setlist or show is started; Difficulty Select commits it when gameplay loads. Anything else that
    /// reaches Difficulty Select (Play With Replay from History) finds nothing armed, and returning to the
    /// library disarms.
    /// </summary>
    public static class ProfilePicks
    {
        private static bool  _armed;
        private static Guid? _profile;

        public static void Arm(Guid? pickingProfile)
        {
            _armed = true;
            _profile = pickingProfile;
        }

        public static void Disarm()
        {
            _armed = false;
            _profile = null;
        }

        /// <summary>Records one pick per song started, then disarms.</summary>
        public static void Commit(IEnumerable<SongEntry> songs, bool isPractice,
            bool hasReplay)
        {
            bool record = AttributionRules.ShouldRecordPick(_armed, _profile, isPractice, hasReplay);
            var profile = _profile;
            Disarm();
            if (!record || songs == null) return;

            try
            {
                foreach (var song in songs) ProfileStore.RecordPick(profile.Value, song);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Profiles: could not record the pick.");
            }
        }
    }
}
