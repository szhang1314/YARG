using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.MusicLibrary
{
    /// <summary>
    /// Which profile the music library's per-profile views (recommendations) are shown for.
    /// Only a view choice: players, their profiles and bindings are left alone.
    /// </summary>
    public static class LibraryProfile
    {
        private static Guid _selectedId;

        /// <summary>
        /// The profiles that can be viewed: active human players in player order,
        /// or every human profile when no human is signed in.
        /// </summary>
        public static List<YargProfile> Candidates()
        {
            var active = PlayerContainer.Players
                .Where(p => p.Profile != null && !p.Profile.IsBot)
                .Select(p => p.Profile)
                .ToList();
            if (active.Count > 0)
            {
                return active;
            }

            return PlayerContainer.Profiles.Where(p => !p.IsBot).ToList();
        }

        /// <summary>The selected profile if it is still a candidate, else the first candidate (or null).</summary>
        public static YargProfile Current
        {
            get
            {
                var candidates = Candidates();
                return candidates.FirstOrDefault(p => p.Id == _selectedId) ?? candidates.FirstOrDefault();
            }
        }

        public static int CandidateCount => Candidates().Count;

        /// <summary>Selects the next candidate (wrapping) and returns it.</summary>
        public static YargProfile Cycle()
        {
            var candidates = Candidates();
            if (candidates.Count == 0)
            {
                return null;
            }

            var current = Current;
            int index = current == null ? -1 : candidates.FindIndex(p => p.Id == current.Id);
            var next = candidates[(index + 1) % candidates.Count];
            _selectedId = next.Id;
            return next;
        }
    }
}
