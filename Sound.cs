using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;

namespace SoundReplacer
{
    /// <summary>A custom sound. The game's clip is made on first use, because the game is not ready for it at load time.</summary>
    internal sealed class Sound
    {
        private static readonly HashSet<Sound> Made = new();
        private static readonly Dictionary<string, Sound> ByContent = new(); // guns share many files: one clip for each

        private readonly string _name;
        private readonly string _path; // null: the samples stay in memory instead
        private WavFile _wav;
        private AudioClip _clip;

        public float Seconds { get; }

        /// <summary>Keeps the samples in memory, for a few short sounds.</summary>
        public Sound(string name, WavFile wav) : this(name, wav, null)
        {
        }

        private Sound(string name, WavFile wav, string path)
        {
            _name = name;
            _wav = wav;
            _path = path;
            Seconds = wav.Seconds;
        }

        /// <summary>
        /// Reads files on all processor cores. Identical files give the same Sound. The samples are read again from disk
        /// when they are needed again. Files that cannot be read are logged and left out.
        /// </summary>
        public static Dictionary<string, Sound> FromFiles(IReadOnlyList<string> paths, string label)
        {
            var read = new (string hash, WavFile wav, string error)[paths.Count];
            Parallel.For(0, paths.Count, i =>
            {
                try
                {
                    var bytes = File.ReadAllBytes(paths[i]);
                    read[i] = (Convert.ToHexString(MD5.HashData(bytes)), WavFile.Parse(bytes), null);
                }
                catch (Exception ex)
                {
                    read[i].error = ex.Message;
                }
            });
            var sounds = new Dictionary<string, Sound>();
            for (var i = 0; i < paths.Count; i++)
            {
                var (hash, wav, error) = read[i];
                if (error != null)
                {
                    Plugin.Logger.LogError($"[{label}] {Path.GetFileName(paths[i])} could not be read: {error}");
                    continue;
                }
                if (!ByContent.TryGetValue(hash, out var sound))
                {
                    ByContent[hash] = sound = new Sound(Path.GetFileNameWithoutExtension(paths[i]), wav, paths[i]);
                }
                sounds[paths[i]] = sound;
            }
            return sounds;
        }

        public AudioClip GetClip()
        {
            if (_clip == null)
            {
                var wav = _wav ?? WavFile.Load(_path);
                var clip = AudioClip.Create(_name, wav.Frames, wav.Channels, wav.Rate, false);
                if (!clip.SetData(wav.Samples, 0))
                {
                    Plugin.Logger.LogError($"{_name}: the game did not accept the sound data");
                }
                _clip = clip.KeepLoaded();
                Made.Add(this);
                if (_path != null)
                {
                    _wav = null;
                }
            }
            return _clip;
        }

        /// <summary>
        /// An audio engine reset (the game does one while a raid loads) empties every clip that was not loaded from disk.
        /// Makes them again and returns the old ones, to destroy once nothing uses them any more.
        /// </summary>
        /// <param name="unneeded">Sounds of guns that are gone; these are made again only when next used.</param>
        public static List<AudioClip> RemakeAll(HashSet<Sound> unneeded)
        {
            var old = new List<AudioClip>();
            var again = new List<Sound>();
            foreach (var sound in Made.ToList())
            {
                if (sound._clip != null)
                {
                    old.Add(sound._clip);
                }
                sound._clip = null;
                if (unneeded.Contains(sound))
                {
                    Made.Remove(sound);
                }
                else
                {
                    again.Add(sound);
                }
            }
            foreach (var batch in again.Chunk(64)) // in batches, so the samples of all sounds are never in memory together
            {
                Parallel.ForEach(batch, sound =>
                {
                    try
                    {
                        sound._wav ??= WavFile.Load(sound._path);
                    }
                    catch (Exception)
                    {
                        // GetClip below tries again and reports it
                    }
                });
                foreach (var sound in batch)
                {
                    try
                    {
                        sound.GetClip();
                    }
                    catch (Exception ex)
                    {
                        Plugin.Logger.LogError($"{sound._name} could not be read again: {ex.Message}");
                    }
                }
            }
            return old;
        }

        public static string Describe(IEnumerable<AudioClip> clips) =>
            string.Join(", ", clips.GroupBy(clip => clip == null ? "destroyed" : clip.loadState.ToString())
                .Select(group => $"{group.Count()} {group.Key}"));
    }
}
