using System;
using SQLite;
using YARG.Core;

namespace YARG.Practice
{
    /// <summary>
    /// One practice loop of one player: completed, restarted, or cut short when leaving. A row of the table
    /// <c>PracticeAttempts</c> in <c>&lt;persistent data&gt;/profiles.db</c>.
    /// DO NOT rename fields without changing the SQL queries in <see cref="PracticeLog"/>.
    /// </summary>
    [Table("PracticeAttempts")]
    public class PracticeAttemptRecord
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        /// <summary>
        /// The person the attempt was logged for while this fork had profiles (qol/profiles). Nobody since
        /// (<see cref="Guid.Empty"/>); the column stays so the rows written before keep theirs.
        /// </summary>
        [Indexed]
        public Guid ProfileId { get; set; }

        [Indexed]
        public DateTime Date { get; set; }

        public byte[] SongChecksum { get; set; }
        public string SongKey      { get; set; }
        public string SongName     { get; set; }
        public string SongArtist   { get; set; }

        /// <summary>"Solo 2", or "Verse 1 → Chorus 2" for a range of sections.</summary>
        public string SectionLabel { get; set; }
        /// <summary>Every section name in the range, '|'-separated.</summary>
        public string SectionNames { get; set; }
        public double StartTime    { get; set; }
        public double EndTime      { get; set; }

        public float      Speed       { get; set; }
        public Instrument Instrument  { get; set; }
        public Difficulty Difficulty  { get; set; }
        public int        NotesHit    { get; set; }
        public int        NotesMissed { get; set; }
        /// <summary>True when the loop reached its end; false for a restart or leaving mid-loop.</summary>
        public bool       Completed   { get; set; }
    }
}
