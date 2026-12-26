using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Il2Cpp;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SoundReplacer
{
    /// <summary>
    /// The replacement gunshots of one weapon. The game's sound banks are shared between guns, so they are
    /// never edited: the weapon gets its own copy of the bank with the custom clips in it.
    /// </summary>
    internal sealed class WeaponSounds
    {
        private static readonly string[] EnvironmentNames = { "outdoor", "indoor" }; // SoundBank.Environments order
        private static readonly string[] DistanceNames = { "close", "distant", "far" }; // EnvironmentVariety.Clips order
        private static readonly Regex FileName = new(
            "^(?<slot>(silenced_)?(outdoor|indoor)_(close|distant|far))(_(?<number>[0-9]+))?$", RegexOptions.IgnoreCase);

        private sealed class BankCopy
        {
            public SoundBank Original;
            public SoundBank Copy;
            public string Prefix;
        }

        private readonly Dictionary<string, List<Sound>> _slots = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<BankCopy> _copies = new();
        private readonly Dictionary<string, List<Sound>> _handling = new(StringComparer.OrdinalIgnoreCase);
        private bool _handlingReported;

        private readonly string _path;
        private bool _loaded;

        public string Folder { get; }

        public WeaponSounds(string folder, string path)
        {
            Folder = folder;
            _path = path;
        }

        /// <summary>Reads the folder the first time the gun is used. There are too many guns to read them all at the start.</summary>
        public bool HasSounds
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    Load();
                }
                return _slots.Count > 0 || _handling.Count > 0;
            }
        }

        /// <summary>True while a weapon may be using the copied banks or clips.</summary>
        public bool InUse { get; private set; }

        public IEnumerable<Sound> Sounds => _slots.Values.Concat(_handling.Values).SelectMany(list => list);

        private void Load()
        {
            var timer = Stopwatch.StartNew();
            // file -> the list it belongs in
            var wanted = new List<(string file, Dictionary<string, List<Sound>> target, string key)>();
            foreach (var file in Files(_path))
            {
                var match = FileName.Match(Path.GetFileNameWithoutExtension(file));
                if (match.Success)
                {
                    wanted.Add((file, _slots, match.Groups["slot"].Value.ToLowerInvariant()));
                }
                else
                {
                    Plugin.Logger.LogWarning($"[{Folder}] {Path.GetFileName(file)} ignored: the name is not one the mod knows, see README.txt");
                }
            }
            var shots = wanted.Count;
            // handling\{the game's event name}_{number}.wav, for example SndMagIn_1.wav
            foreach (var file in Files(Path.Combine(_path, "handling")))
            {
                wanted.Add((file, _handling, Regex.Replace(Path.GetFileNameWithoutExtension(file), "_[0-9]+$", "")));
            }

            var sounds = Sound.FromFiles(wanted.Select(x => x.file).ToList(), Folder);
            foreach (var (file, target, key) in wanted)
            {
                if (!sounds.TryGetValue(file, out var sound))
                {
                    continue;
                }
                if (!target.TryGetValue(key, out var list))
                {
                    target[key] = list = new List<Sound>();
                }
                list.Add(sound);
            }
            Plugin.Logger.LogInfo($"[{Folder}] loaded {sounds.Count} of {wanted.Count} files ({shots} shots or explosions, {wanted.Count - shots} handling) in {timer.ElapsedMilliseconds} ms");
        }

        private IEnumerable<string> Files(string path)
        {
            if (!Directory.Exists(path))
            {
                return Array.Empty<string>();
            }
            var files = Directory.GetFiles(path).OrderBy(file => file, StringComparer.OrdinalIgnoreCase)
                .ToLookup(file => Path.GetExtension(file).ToLowerInvariant());
            foreach (var other in files.Where(group => group.Key != ".wav" && group.Key != ".txt").SelectMany(group => group))
            {
                Plugin.Logger.LogWarning($"[{Folder}] {Path.GetFileName(other)} ignored: only .wav files work");
            }
            return files[".wav"];
        }

        /// <summary>The list of handling sounds belongs to this one weapon object, so it can be changed directly.</summary>
        private void ReplaceHandling(BaseSoundPlayer player)
        {
            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var main = player.MainSounds;
            for (var i = 0; main != null && i < main.Length; i++)
            {
                ReplaceHandling(main[i], found);
            }
            var additional = player.AdditionalSounds;
            for (var i = 0; additional != null && i < additional.Count; i++)
            {
                ReplaceHandling(additional[i], found);
            }
            if (_handlingReported)
            {
                return;
            }
            _handlingReported = true;
            Plugin.Logger.LogInfo($"[{Folder}] handling sounds replaced: {(found.Count == 0 ? "none" : string.Join(", ", found))}");
            foreach (var action in _handling.Keys.Where(action => !found.Contains(action)))
            {
                Plugin.Logger.LogWarning($"[{Folder}] handling\\{action} files are not used: there is no such sound to replace");
            }
        }

        private void ReplaceHandling(BaseSoundPlayer.SoundElement element, HashSet<string> found)
        {
            if (element?.EventName == null || !_handling.TryGetValue(element.EventName, out var sounds))
            {
                return;
            }
            element.SoundClips = Clips(sounds);
            found.Add(element.EventName);
        }

        /// <summary>Must run before the player picks its active bank, i.e. before InitInternal.</summary>
        public void ApplyTo(WeaponSoundPlayer player)
        {
            InUse = true;
            if (_handling.Count > 0)
            {
                ReplaceHandling(player);
            }
            var body = Replace(player.Body, "");
            if (body != null)
            {
                player.Body = body;
            }
            var silenced = Replace(player.BodySilenced, "silenced_");
            if (silenced != null)
            {
                player.BodySilenced = silenced;
            }
        }

        /// <summary>For things without shots, such as a grenade in the hands.</summary>
        public void ApplyHandling(BaseSoundPlayer player)
        {
            InUse = true;
            if (_handling.Count > 0)
            {
                ReplaceHandling(player);
            }
        }

        /// <summary>The bank to use instead of one that does not belong to a gun (an explosion), or null to leave it.</summary>
        public SoundBank CopyOf(SoundBank bank)
        {
            InUse = true;
            return Replace(bank, "");
        }

        /// <summary>Puts the newly made clips in place of the ones an audio engine reset emptied.</summary>
        public void Refresh(IEnumerable<BaseSoundPlayer> players)
        {
            foreach (var bank in _copies.Where(bank => bank.Copy != null))
            {
                ForEachSlot(bank.Copy, bank.Prefix, (_, distance, sounds) => distance.Clips = Clips(sounds));
            }
            if (_handling.Count > 0)
            {
                foreach (var player in players)
                {
                    ReplaceHandling(player);
                }
            }
        }

        /// <summary>No weapon of this kind is left: gives back the copied banks. Everything is made again on next use.</summary>
        public void Release()
        {
            InUse = false;
            foreach (var bank in _copies)
            {
                if (bank.Original != null)
                {
                    bank.Original.UnloadAudioData(); // the extra user added in Build
                }
                if (bank.Copy != null)
                {
                    Object.Destroy(bank.Copy);
                }
            }
            _copies.Clear();
        }

        /// <summary>For the log: the state of the custom clips in the bank this weapon fires from.</summary>
        public string DescribeActive(WeaponSoundPlayer player)
        {
            var active = player._currentActiveBank;
            var bank = active == null ? null : _copies.FirstOrDefault(known => known.Copy == active);
            if (bank == null)
            {
                return $"the active bank is {(active == null ? "empty" : active.name)}, not one of ours";
            }
            var clips = new List<AudioClip>();
            ForEachSlot(bank.Copy, bank.Prefix, (_, distance, _) => clips.AddRange(distance.Clips));
            return $"active bank {active.name}, custom clips: {Sound.Describe(clips)}";
        }

        private static Il2CppReferenceArray<AudioClip> Clips(List<Sound> sounds) =>
            new(sounds.Select(sound => sound.GetClip()).ToArray());

        private void ForEachSlot(SoundBank bank, string prefix, Action<string, DistanceVarity, List<Sound>> action)
        {
            var environments = bank.Environments;
            for (var e = 0; e < environments.Length && e < EnvironmentNames.Length; e++)
            {
                var distances = environments[e].Clips;
                for (var d = 0; d < distances.Length && d < DistanceNames.Length; d++)
                {
                    var slot = $"{prefix}{EnvironmentNames[e]}_{DistanceNames[d]}";
                    // A slot the game leaves empty has no distance setting to go with it, so it stays empty.
                    if (distances[d].Clips.Length > 0 && _slots.TryGetValue(slot, out var sounds))
                    {
                        action(slot, distances[d], sounds);
                    }
                }
            }
        }

        /// <summary>The bank to use instead, or null to leave the weapon as it is.</summary>
        private SoundBank Replace(SoundBank bank, string prefix)
        {
            if (bank == null || !_slots.Keys.Any(slot => slot.StartsWith("silenced_") == (prefix.Length > 0)))
            {
                return null;
            }

            // The game destroys banks when it unloads their bundle; a copy of such a bank has lost its original clips.
            for (var i = _copies.Count - 1; i >= 0; i--)
            {
                if (_copies[i].Original == null || _copies[i].Copy == null)
                {
                    if (_copies[i].Copy != null)
                    {
                        Object.Destroy(_copies[i].Copy);
                    }
                    _copies.RemoveAt(i);
                }
            }
            foreach (var known in _copies)
            {
                if (known.Copy == bank)
                {
                    return null; // weapons are pooled and initialised again: this one already has our bank
                }
                if (known.Original == bank)
                {
                    return known.Copy;
                }
            }

            var copy = Build(bank, prefix);
            if (copy != null)
            {
                _copies.Add(new BankCopy { Original = bank, Copy = copy, Prefix = prefix });
            }
            return copy;
        }

        private SoundBank Build(SoundBank original, string prefix)
        {
            var copy = Object.Instantiate(original.Cast<Object>()).TryCast<SoundBank>();
            if (copy == null)
            {
                Plugin.Logger.LogError($"[{Folder}] the sound bank {original.name} could not be copied");
                return null;
            }
            copy.name = $"{original.name}_{Folder}";
            copy.KeepLoaded();

            var longest = original._clipLiength;
            var replaced = new List<string>();
            var unused = new HashSet<string>(_slots.Keys.Where(slot => slot.StartsWith("silenced_") == (prefix.Length > 0)));
            ForEachSlot(copy, prefix, (slot, distance, sounds) =>
            {
                var before = distance.Clips.Length;
                distance.Clips = Clips(sounds);
                longest = Math.Max(longest, sounds.Max(sound => sound.Seconds));
                unused.Remove(slot);
                replaced.Add($"{slot} ({before} original -> {sounds.Count} custom)");
            });
            copy._clipLiength = longest;
            copy._maxClipsCount = 0; // counted again by the game on first use

            // Banks count their users and unload their clips at zero. The slots we did not replace still use the
            // original's clips, and other guns share those, so one extra user on each keeps them in memory.
            original.LoadAudioData();
            copy.LoadAudioData();

            Plugin.Logger.LogInfo($"[{Folder}] {original.name}: replaced {(replaced.Count == 0 ? "nothing" : string.Join(", ", replaced))}");
            foreach (var slot in unused)
            {
                Plugin.Logger.LogWarning($"[{Folder}] {slot} files are not used: there is no such sound to replace");
            }
            return copy;
        }
    }
}
