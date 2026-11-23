using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The player's own music, one library for the whole mod: every .mp3, .ogg and .wav file directly in the "Music"
    // folder next to the mod's DLL, in file-name order. No music ships with the mod. The folder is read again when a
    // jukebox is used and the list is older than a few seconds, so files added while the game runs show up.
    public static class MusicLibrary
    {
        public class Track
        {
            public string FileName;   // "Song.mp3": what a jukebox saves
            public string Name;       // "Song": what the player sees
            public string Path;       // the full path FMOD opens
        }

        public static readonly string[] Extensions = { ".mp3", ".ogg", ".wav" };
        public static float RefreshSeconds = 5f;   // how old the list may be before a jukebox's use reads the folder again

        public static string Folder { get; } = System.IO.Path.Combine(
            System.IO.Path.GetDirectoryName(typeof(MusicLibrary).Assembly.Location) ?? "", "Music");

        private static readonly List<Track> _tracks = new List<Track>();
        private static float _readAt = -1000f;
        private static bool _readFailed;

        public static IReadOnlyList<Track> Tracks => _tracks;
        public static int Count => _tracks.Count;

        // At start: the folder and a short note on what goes in it, if they are missing.
        public static void EnsureFolder()
        {
            try
            {
                if (!Directory.Exists(Folder))
                {
                    Directory.CreateDirectory(Folder);
                    Plugin.Logger.LogInfo($"Jukebox: made the music folder {Folder}");
                }
                var readme = System.IO.Path.Combine(Folder, "readme.txt");
                if (!File.Exists(readme))
                {
                    File.WriteAllText(readme,
                        "Habitat Solution Jukebox\r\n" +
                        "\r\n" +
                        "Put your own music here: .mp3, .ogg or .wav files, directly in this folder (subfolders are not read).\r\n" +
                        "The Jukebox plays them in file-name order; a track's name is its file name without the extension.\r\n" +
                        "Files added while the game runs show up the next time a Jukebox is used.\r\n" +
                        "No music comes with the mod.\r\n");
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"Jukebox: could not make the music folder {Folder}: {e.Message}");
            }
            Refresh(true);
        }

        // Reads the folder again when the list is older than RefreshSeconds (or always, with force).
        public static void Refresh(bool force = false)
        {
            if (!force && Time.realtimeSinceStartup - _readAt < RefreshSeconds)
                return;
            _readAt = Time.realtimeSinceStartup;

            var found = new List<Track>();
            try
            {
                if (Directory.Exists(Folder))
                {
                    // every file, then by extension: a "*.mp3" pattern on Windows also matches ".mp3x"
                    foreach (var path in Directory.GetFiles(Folder, "*", SearchOption.TopDirectoryOnly))
                    {
                        var extension = System.IO.Path.GetExtension(path);
                        if (Array.FindIndex(Extensions, e => string.Equals(e, extension, StringComparison.OrdinalIgnoreCase)) < 0)
                            continue;
                        found.Add(new Track
                        {
                            FileName = System.IO.Path.GetFileName(path),
                            Name = System.IO.Path.GetFileNameWithoutExtension(path),
                            Path = path,
                        });
                    }
                }
                _readFailed = false;
            }
            catch (Exception e)
            {
                if (!_readFailed)
                    Plugin.Logger.LogWarning($"Jukebox: could not read the music folder {Folder}: {e.Message}");
                _readFailed = true;
                return;   // keep the list we had
            }
            found.Sort((a, b) => Compare(a.FileName, b.FileName));

            var changed = found.Count != _tracks.Count;
            for (var i = 0; !changed && i < found.Count; i++)
                changed = found[i].FileName != _tracks[i].FileName;
            _tracks.Clear();
            _tracks.AddRange(found);
            if (changed)
                Plugin.Logger.LogInfo($"Jukebox: {_tracks.Count} track(s) in {Folder}");
        }

        public static int Compare(string a, string b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase);

        public static Track At(int index) => index >= 0 && index < _tracks.Count ? _tracks[index] : null;

        public static int IndexOf(string fileName)
        {
            if (string.IsNullOrEmpty(fileName))
                return -1;
            for (var i = 0; i < _tracks.Count; i++)
                if (string.Equals(_tracks[i].FileName, fileName, StringComparison.OrdinalIgnoreCase))
                    return i;
            return -1;
        }

        // The track after (step +1) or before (step -1) the named one, round the list. A file that has gone from the
        // folder still has its place in the order, so "next" goes on from where it was.
        public static Track Neighbour(string fileName, int step)
        {
            if (_tracks.Count == 0)
                return null;
            var index = IndexOf(fileName);
            if (index >= 0)
                return _tracks[((index + step) % _tracks.Count + _tracks.Count) % _tracks.Count];
            if (string.IsNullOrEmpty(fileName))
                return _tracks[0];
            var after = _tracks.FindIndex(t => Compare(t.FileName, fileName) > 0);   // where it would stand
            if (step > 0)
                return _tracks[after < 0 ? 0 : after];
            var before = (after < 0 ? _tracks.Count : after) - 1;
            return _tracks[before < 0 ? _tracks.Count - 1 : before];
        }
    }
}
