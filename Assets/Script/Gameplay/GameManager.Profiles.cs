using System;
using System.Collections.Generic;
using YARG.Core.Logging;
using YARG.Profiles;
using YARG.Song.Recommendations;

namespace YARG.Gameplay
{
    // QoL profiles: performance credit for everyone who played (profiles.db), next to the stock scores.db write.
    public partial class GameManager
    {
        /// <summary>One Performances row per human player with a profile ("Who's playing?").</summary>
        private void RecordProfilePerformances()
        {
            try
            {
                bool watchingReplay = !GlobalVariables.State.PlayingWithReplay && ReplayInfo != null;
                var rows = new List<PerformanceRecord>();
                var now = DateTime.Now;
                foreach (var player in _players)
                {
                    var connection = player.Player.Profile;
                    var outcome = new PlayerOutcome
                    {
                        ConnectionId = connection.Id,
                        ProfileId = ProfileStore.GetConnectionProfile(connection.Id),
                        IsBot = connection.IsBot,
                        IsReplay = player.Player.IsReplay,
                        SittingOut = player.Player.SittingOut,
                        NotesHit = player.BaseStats.NotesHit,
                        NotesMissed = player.BaseStats.NotesMissed,
                    };

                    if (!AttributionRules.ShouldRecordPerformance(IsPractice, watchingReplay, outcome)) continue;

                    rows.Add(new PerformanceRecord
                    {
                        ProfileId = outcome.ProfileId.Value,
                        Date = now,
                        ConnectionId = connection.Id,
                        SongChecksum = Song.Hash.HashBytes,
                        SongKey = LibrarySongKeys.KeyOf(Song),
                        SongName = Song.Name.Original,
                        SongArtist = Song.Artist.Original,
                        Genre = Song.Genre.Original,
                        Instrument = connection.CurrentInstrument,
                        Difficulty = connection.CurrentDifficulty,
                        Percent = AttributionRules.Percent(outcome.NotesHit, outcome.NotesMissed),
                        NotesHit = outcome.NotesHit,
                        NotesMissed = outcome.NotesMissed,
                        // YARG's own, whichever scoring is shown, so that all rows compare
                        Score = player.BaseStats.TotalScore,
                        Stars = (int) player.BaseStats.Stars,
                        IsFc = player.IsFc,
                        SongSpeed = SongSpeed,
                    });
                }

                ProfileStore.RecordPerformances(rows);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Profiles: could not record performances.");
            }
        }
    }
}
