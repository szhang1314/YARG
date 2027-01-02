using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Logging;
using YARG.Assets.Script.Helpers;
using YARG.Practice;
using YARG.Song.Recommendations;

namespace YARG.Gameplay
{
    // QoL practice log: one practice attempt per player, each time a loop completes or restarts, the section
    // changes, or the run ends (read by Practice Improvement). Nobody is asked who is playing: every real
    // player's loop is logged.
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
                    int notesHit = player.BaseStats.NotesHit;
                    int notesMissed = player.BaseStats.NotesMissed;

                    if (!PracticeRules.ShouldLogAttempt(connection.IsBot, player.Player.IsReplay,
                        player.Player.SittingOut, notesHit, notesMissed, completed))
                    {
                        continue;
                    }

                    rows.Add(new PracticeAttemptRecord
                    {
                        ProfileId = Guid.Empty,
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
                        NotesHit = notesHit,
                        NotesMissed = notesMissed,
                        Completed = completed,
                    });
                }

                PracticeLog.Record(rows);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Practice log: could not log the practice attempt.");
            }
        }
    }
}
