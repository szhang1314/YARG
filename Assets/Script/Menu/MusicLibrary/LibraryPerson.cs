using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.MusicLibrary
{
    /// <summary>
    /// Someone the music library's per-person views (recommendations) can be shown for: a person from
    /// <see cref="PeopleStore"/>, or an instrument connection no person owns, standing in as its own
    /// pseudo-person (named after the connection) so nothing disappears for users who never set up people.
    /// </summary>
    public sealed class LibraryPerson
    {
        /// <summary>"person:&lt;id&gt;" or "connection:&lt;id&gt;"; remembered as the last choice.</summary>
        public readonly string Key;
        public readonly string Name;
        public readonly IReadOnlyList<Guid> ConnectionIds;

        private LibraryPerson(string key, string name, IReadOnlyList<Guid> connectionIds)
        {
            Key = key;
            Name = name;
            ConnectionIds = connectionIds;
        }

        public static LibraryPerson From(Person person) =>
            new("person:" + person.Id, person.Name, person.Connections.ToArray());

        public static LibraryPerson From(YargProfile connection) =>
            new("connection:" + connection.Id, connection.Name, new[] { connection.Id });

        /// <summary>The first signed-in human player playing through one of this person's connections.</summary>
        public YargProfile ActiveConnection =>
            PlayerContainer.Players
                .Select(p => p.Profile)
                .FirstOrDefault(p => p != null && !p.IsBot && ConnectionIds.Contains(p.Id));
    }

    /// <summary>
    /// Which person the music library is shown for. Only a view choice: players, connections and bindings
    /// are left alone.
    /// </summary>
    /// <remarks>
    /// Candidates: every person, then each unlinked human connection that is signed in (or, when none is,
    /// every unlinked human connection, so a setup without people behaves as before).
    /// Current: the person chosen with the switch since the signed-in players last changed; else the owner of
    /// the first signed-in human player's connection; else the last chosen person (peopleLastViewed.json);
    /// else the first candidate.
    /// </remarks>
    public static class LibraryPersonSelection
    {
        private static string _chosenKey;
        private static string _chosenForPlayers;

        public static List<LibraryPerson> Candidates()
        {
            var result = PeopleStore.People.Select(LibraryPerson.From).ToList();

            var unlinked = PlayerContainer.Profiles
                .Where(c => !c.IsBot && PeopleStore.OwnerOf(c.Id) == null)
                .ToList();
            var unlinkedActive = unlinked.Where(PlayerContainer.IsProfileTaken).ToList();
            result.AddRange((unlinkedActive.Count > 0 ? unlinkedActive : unlinked).Select(LibraryPerson.From));

            return result;
        }

        public static LibraryPerson Current
        {
            get
            {
                var candidates = Candidates();
                if (candidates.Count == 0) return null;

                if (_chosenKey != null && _chosenForPlayers == ActivePlayersSignature())
                {
                    var chosen = candidates.FirstOrDefault(c => c.Key == _chosenKey);
                    if (chosen != null) return chosen;
                }

                var firstActive = PlayerContainer.Players
                    .Select(p => p.Profile)
                    .FirstOrDefault(p => p != null && !p.IsBot);
                if (firstActive != null)
                {
                    var owner = candidates.FirstOrDefault(c => c.ConnectionIds.Contains(firstActive.Id));
                    if (owner != null) return owner;
                }

                return candidates.FirstOrDefault(c => c.Key == PeopleStore.LastViewed) ?? candidates[0];
            }
        }

        public static int CandidateCount => Candidates().Count;

        /// <summary>Selects the next candidate (wrapping), remembers it and returns it.</summary>
        public static LibraryPerson Cycle()
        {
            var candidates = Candidates();
            if (candidates.Count == 0) return null;

            var current = Current;
            int index = current == null ? -1 : candidates.FindIndex(c => c.Key == current.Key);
            var next = candidates[(index + 1) % candidates.Count];

            _chosenKey = next.Key;
            _chosenForPlayers = ActivePlayersSignature();
            PeopleStore.LastViewed = next.Key;
            return next;
        }

        /// <summary>A switch choice holds until the signed-in human players change.</summary>
        private static string ActivePlayersSignature()
        {
            return string.Join(",", PlayerContainer.Players
                .Where(p => p.Profile != null && !p.Profile.IsBot)
                .Select(p => p.Profile.Id));
        }
    }
}
