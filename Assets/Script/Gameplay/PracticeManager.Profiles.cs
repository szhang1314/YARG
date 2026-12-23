using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Logging;
using YARG.Assets.Script.Helpers;
using YARG.Profiles;
using YARG.Song.Recommendations;

namespace YARG.Gameplay
{
    // QoL profiles: one practice attempt per player with a profile, each time a loop completes or restarts,
    // the section changes, or the run ends (read by the Improvement menu).
    public partial class PracticeManager
    {
        /// <param name="completed">True when the loop reached its end.</param>
        public void LogAttempts(bool completed)
        {
            if (!HasSelectedSection || _chart == null || GameManager.Song == null) return;

            try
            {
                var sections = _chart.Sections
                    .Where(s => s.Tick < _tickEnd && s.TickEnd > _tickStart)
                    .Select(s => PracticeSectionHelper.ParseSectionName(s.Name))
                    .ToList();
                string label = sections.Count switch
                {
                    0 => string.Empty,
                    1 => sections[0],
                    _ => sections[0] + " → " + sections[^1],
                };

                var song = GameManager.Song;
                var rows = new List<PracticeAttemptRecord>();
                var now = DateTime.Now;
                foreach (var player in GameManager.Players)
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

                    if (!AttributionRules.ShouldLogPracticeAttempt(outcome, completed)) continue;

                    rows.Add(new PracticeAttemptRecord
                    {
                        ProfileId = outcome.ProfileId.Value,
                        Date = now,
                        SongChecksum = song.Hash.HashBytes,
                        SongKey = LibrarySongKeys.KeyOf(song),
                        SongName = song.Name.Original,
                        SongArtist = song.Artist.Original,
                        SectionLabel = label,
                        SectionNames = string.Join("|", sections),
                        StartTime = TimeStart,
                        EndTime = TimeEnd,
                        Speed = GameManager.SongSpeed,
                        Instrument = connection.CurrentInstrument,
                        Difficulty = connection.CurrentDifficulty,
                        NotesHit = outcome.NotesHit,
                        NotesMissed = outcome.NotesMissed,
                        Completed = completed,
                    });
                }

                ProfileStore.RecordPracticeAttempts(rows);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Profiles: could not log the practice attempt.");
            }
        }
    }
}
