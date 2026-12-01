using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using YARG.Core.Logging;
using YARG.Helpers;

namespace YARG.Player
{
    /// <summary>
    /// A person whose taste the song recommendations follow (QoL fork). One person can play through
    /// several instrument connections (YARG's <c>YargProfile</c>s), e.g. a guitar one and a drums one.
    /// </summary>
    public sealed class Person
    {
        [JsonProperty("id")]
        public Guid Id;

        [JsonProperty("name")]
        public string Name;

        /// <summary>Ids of the connections (<c>YargProfile.Id</c>) this person plays through.</summary>
        [JsonProperty("connections")]
        public List<Guid> Connections = new();
    }

    /// <summary>
    /// The people list, <c>&lt;persistent data&gt;/people.json</c>: a JSON array of
    /// <c>{ "id": Guid, "name": string, "connections": [connection Guid, ...] }</c>.
    /// Each connection belongs to at most one person. Kept outside the profiles file because
    /// <c>YargProfile</c> lives in the YARG.Core submodule.
    /// </summary>
    public static class PeopleStore
    {
        private const string FILE_NAME      = "people.json";
        private const string LAST_VIEW_FILE = "peopleLastViewed.json";

        private static string FilePath     => Path.Combine(PathHelper.PersistentDataPath, FILE_NAME);
        private static string LastViewPath => Path.Combine(PathHelper.PersistentDataPath, LAST_VIEW_FILE);

        private static List<Person> _people;
        private static string _lastViewed;
        private static bool _lastViewedLoaded;

        public static IReadOnlyList<Person> People
        {
            get
            {
                EnsureLoaded();
                return _people;
            }
        }

        public static Person Get(Guid personId)
        {
            EnsureLoaded();
            return _people.FirstOrDefault(p => p.Id == personId);
        }

        /// <returns>The person who plays through this connection, or null.</returns>
        public static Person OwnerOf(Guid connectionId)
        {
            EnsureLoaded();
            return _people.FirstOrDefault(p => p.Connections.Contains(connectionId));
        }

        public static bool NameTaken(string name, Person except = null)
        {
            EnsureLoaded();
            return _people.Any(p => p != except &&
                string.Equals(p.Name, name, StringComparison.CurrentCultureIgnoreCase));
        }

        public static Person Create(string name)
        {
            EnsureLoaded();
            var person = new Person { Id = Guid.NewGuid(), Name = name.Trim() };
            _people.Add(person);
            Save();
            return person;
        }

        public static void Rename(Person person, string name)
        {
            if (person == null || string.IsNullOrWhiteSpace(name)) return;
            person.Name = name.Trim();
            Save();
        }

        /// <summary>Removes the person. Their connections become unlinked; scores are untouched.</summary>
        public static void Delete(Person person)
        {
            EnsureLoaded();
            if (person == null || !_people.Remove(person)) return;
            Save();
        }

        /// <summary>Links the connection to <paramref name="person"/> (null = to nobody), unlinking any other owner.</summary>
        public static void Assign(Guid connectionId, Person person)
        {
            EnsureLoaded();
            var current = OwnerOf(connectionId);
            if (current == person) return;

            current?.Connections.Remove(connectionId);
            person?.Connections.Add(connectionId);
            Save();
        }

        #region Last viewed (song select)

        /// <summary>Key of the person last chosen with the song-select switch (see <c>LibraryPerson</c>).</summary>
        public static string LastViewed
        {
            get
            {
                if (!_lastViewedLoaded)
                {
                    _lastViewedLoaded = true;
                    try
                    {
                        if (File.Exists(LastViewPath))
                        {
                            _lastViewed = JsonConvert.DeserializeObject<LastViewData>(File.ReadAllText(LastViewPath))
                                ?.LastPerson;
                        }
                    }
                    catch (Exception e)
                    {
                        YargLogger.LogException(e, "People: could not read the last viewed person.");
                    }
                }

                return _lastViewed;
            }
            set
            {
                _lastViewedLoaded = true;
                if (_lastViewed == value) return;
                _lastViewed = value;
                WriteAtomic(LastViewPath,
                    JsonConvert.SerializeObject(new LastViewData { LastPerson = value }, Formatting.Indented));
            }
        }

        private sealed class LastViewData
        {
            [JsonProperty("lastPerson")]
            public string LastPerson;
        }

        #endregion

        #region Load / save

        private static void EnsureLoaded()
        {
            if (_people != null) return;

            _people = new List<Person>();
            string path = FilePath;
            try
            {
                if (!File.Exists(path)) return;

                var loaded = JsonConvert.DeserializeObject<List<Person>>(File.ReadAllText(path));
                if (loaded != null)
                {
                    _people = Normalize(loaded);
                }
            }
            catch (Exception e)
            {
                // Keep the unreadable file for the user, start with nobody
                YargLogger.LogException(e, $"People: could not read `{path}`; starting with an empty list.");
                try
                {
                    File.Copy(path, path + ".corrupt", true);
                }
                catch
                {
                    // Nothing more to do
                }
            }
        }

        /// <summary>Drops broken entries and gives each connection to its first owner only.</summary>
        private static List<Person> Normalize(List<Person> loaded)
        {
            var result = new List<Person>();
            var ids = new HashSet<Guid>();
            var claimed = new HashSet<Guid>();
            foreach (var person in loaded)
            {
                if (person == null) continue;

                if (person.Id == Guid.Empty || !ids.Add(person.Id))
                {
                    person.Id = Guid.NewGuid();
                    ids.Add(person.Id);
                }

                person.Name = string.IsNullOrWhiteSpace(person.Name) ? "?" : person.Name.Trim();
                person.Connections = (person.Connections ?? new List<Guid>())
                    .Where(c => c != Guid.Empty && claimed.Add(c))
                    .ToList();
                result.Add(person);
            }

            return result;
        }

        private static void Save()
        {
            WriteAtomic(FilePath, JsonConvert.SerializeObject(_people, Formatting.Indented));
        }

        /// <summary>Writes a temp file next to <paramref name="path"/>, then swaps it in.</summary>
        private static void WriteAtomic(string path, string contents)
        {
            string temp = path + ".tmp";
            try
            {
                File.WriteAllText(temp, contents);
                if (File.Exists(path))
                {
                    File.Replace(temp, path, null);
                }
                else
                {
                    File.Move(temp, path);
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"People: could not save `{path}`.");
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                catch
                {
                    // Nothing more to do
                }
            }
        }

        #endregion
    }
}
