using System;
using SQLite;
using YARG.Core;

namespace YARG.Profiles
{
    // Tables of <persistent data>/profiles.db (QoL fork). A profile is a person: their taste (onboarding answers
    // and picks) and their history (performances and practice attempts). It is independent of the instrument
    // connections (stock YARG profiles), which are only remembered as "who last played through this connection".
    // DO NOT rename fields without changing the SQL queries in ProfileStore.

    [Table("Profiles")]
    public class ProfileRecord
    {
        [PrimaryKey]
        public Guid Id { get; set; }

        public string   Name      { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    /// <summary>An onboarding answer (genre, artist or song), a weighted pseudo-pick for the recommender.</summary>
    [Table("Seeds")]
    public class SeedRecord
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public Guid ProfileId { get; set; }

        /// <summary><see cref="SeedKind"/>: 0 genre, 1 artist, 2 song.</summary>
        public int    Kind         { get; set; }
        public string Display      { get; set; }
        public string Key          { get; set; }
        public byte[] SongChecksum { get; set; }
        public int    Position     { get; set; }
    }

    /// <summary>A song started from Quickplay while this profile was the picking profile. Taste history.</summary>
    [Table("Picks")]
    public class PickRecord
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public Guid ProfileId { get; set; }

        [Indexed]
        public DateTime Date { get; set; }

        public byte[] SongChecksum { get; set; }
        public string SongKey      { get; set; }
        public string SongName     { get; set; }
        public string SongArtist   { get; set; }
        public string Genre        { get; set; }
    }

    /// <summary>One player's finished (non-practice, non-replay) song. Performance history, never taste.</summary>
    [Table("Performances")]
    public class PerformanceRecord
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public Guid ProfileId { get; set; }

        [Indexed]
        public DateTime Date { get; set; }

        /// <summary>The instrument connection (stock YARG profile) the song was played through.</summary>
        public Guid ConnectionId { get; set; }

        public byte[] SongChecksum { get; set; }
        public string SongKey      { get; set; }
        public string SongName     { get; set; }
        public string SongArtist   { get; set; }
        /// <summary>The song's genre when it was played.</summary>
        public string Genre        { get; set; }

        public Instrument Instrument  { get; set; }
        public Difficulty Difficulty  { get; set; }
        /// <summary>NotesHit / (NotesHit + NotesMissed), 0–1.</summary>
        public float      Percent     { get; set; }
        public int        NotesHit    { get; set; }
        public int        NotesMissed { get; set; }
        public int        Score       { get; set; }
        public int        Stars       { get; set; }
        public bool       IsFc        { get; set; }
        public float      SongSpeed   { get; set; }
    }

    /// <summary>One practice loop of one player: completed, restarted, or cut short when leaving.</summary>
    [Table("PracticeAttempts")]
    public class PracticeAttemptRecord
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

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

    /// <summary>The profile last assigned to a player on this instrument connection (the "Who's playing?" default).</summary>
    [Table("ConnectionProfiles")]
    public class ConnectionProfileRecord
    {
        [PrimaryKey]
        public Guid ConnectionId { get; set; }

        public Guid ProfileId { get; set; }
    }

    /// <summary>Small key/value store (one-time migration flags).</summary>
    [Table("Meta")]
    public class MetaRecord
    {
        [PrimaryKey]
        public string Key { get; set; }

        public string Value { get; set; }
    }
}
