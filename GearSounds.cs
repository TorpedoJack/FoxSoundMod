using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using EFT;
using EFT.NextObservedPlayer;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SoundReplacer
{
    /// <summary>
    /// Replacement sounds of moving gear: gear\{the game's clip name}.wav, for example gear_stereo1.wav.
    /// Everyone shares these banks and they are meant to change for everyone, so they are edited in memory, not copied.
    /// </summary>
    internal static class GearSounds
    {
        // The game has more variations of these than the sound packs do. The numbers without a file repeat the custom
        // ones, or original and custom sounds would alternate at random.
        private static readonly string[] Filled = { "gear_stereo", "gear_fast_stereo" };

        private static readonly Dictionary<string, Sound> Sounds = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, List<string>> Families = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<SoundBank> Edited = new();
        private static readonly HashSet<string> Reported = new();

        public static bool HasSounds => Sounds.Count > 0;

        public static void Load(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }
            foreach (var file in Directory.GetFiles(path, "*.wav"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                try
                {
                    // Not Sound.FromFiles: that shares clips between files, and Refresh needs each clip to keep its own name.
                    Sounds[name] = new Sound(name, WavFile.Load(file));
                }
                catch (Exception ex)
                {
                    Plugin.Logger.LogError($"[gear] {name}.wav could not be read: {ex.Message}");
                }
            }
            foreach (var family in Filled)
            {
                var names = Sounds.Keys.Where(name => Split(name).family.Equals(family, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(name => Split(name).number).ToList();
                if (names.Count > 0)
                {
                    Families[family] = names;
                }
            }
            if (HasSounds)
            {
                Plugin.Logger.LogInfo($"[gear] loaded {Sounds.Count} sounds");
            }
        }

        private static (string family, int number) Split(string name)
        {
            var match = Regex.Match(name, "^(.*?)([0-9]{1,6})$");
            return match.Success ? (match.Groups[1].Value, int.Parse(match.Groups[2].Value)) : (name, 0);
        }

        /// <summary>The name of the custom sound to play for an original clip, or null.</summary>
        private static string FileFor(string clip)
        {
            if (Sounds.ContainsKey(clip))
            {
                return clip;
            }
            var (family, number) = Split(clip);
            return Families.TryGetValue(family, out var names) ? names[Math.Max(0, number - 1) % names.Count] : null;
        }

        /// <summary>
        /// Called for every player and bot that is set up. The game can drop the banks between raids and load them
        /// again, and then they hold the original sounds again.
        /// </summary>
        public static void ApplyTo(EFT.Sounds sounds)
        {
            if (!HasSounds || sounds == null)
            {
                return;
            }
            Edited.RemoveAll(bank => bank == null);
            foreach (var bank in Banks(sounds))
            {
                if (bank != null && !Edited.Any(known => known == bank))
                {
                    Edit(bank);
                }
            }
        }

        private static IEnumerable<SoundBank> Banks(EFT.Sounds sounds) => new[]
        {
            sounds.Gear, sounds.GearMedium, sounds.GearFast, sounds.GearVault, sounds.GearSprintVault, sounds.GearClimb
        };

        private static void Edit(SoundBank bank)
        {
            var before = 0;
            var longest = bank._clipLiength;
            var used = new HashSet<string>();
            ForEachSlot(bank, slot =>
            {
                var clips = slot.Clips;
                var changed = new AudioClip[clips.Length];
                var any = false;
                for (var i = 0; i < clips.Length; i++)
                {
                    changed[i] = clips[i];
                    var file = clips[i] == null ? null : FileFor(clips[i].name);
                    var custom = file == null ? null : Sounds[file].GetClip();
                    if (custom == null)
                    {
                        continue;
                    }
                    changed[i] = custom;
                    any = true;
                    before++;
                    used.Add(file);
                    longest = Math.Max(longest, Sounds[file].Seconds);
                }
                if (any)
                {
                    slot.Clips = new Il2CppReferenceArray<AudioClip>(changed);
                }
            });
            Edited.Add(bank);
            if (used.Count == 0)
            {
                return;
            }
            bank._clipLiength = longest;
            // Banks count their users and unload their clips at zero, which would empty the custom ones for good.
            // One extra user that never leaves prevents that.
            bank.LoadAudioData();
            if (Reported.Add(bank.name))
            {
                Plugin.Logger.LogInfo($"[gear] {bank.name}: {before} original sounds replaced with {used.Count} custom ones");
            }
        }

        /// <summary>
        /// Puts the newly made clips in place of the ones an audio engine reset emptied.
        /// Call it after Sound.RemakeAll and before the old clips are destroyed, because they are found by their name.
        /// </summary>
        public static void Refresh()
        {
            Edited.RemoveAll(bank => bank == null);
            foreach (var bank in Edited)
            {
                ForEachSlot(bank, slot =>
                {
                    var clips = slot.Clips;
                    for (var i = 0; i < clips.Length; i++)
                    {
                        var file = clips[i] == null ? null : FileFor(clips[i].name);
                        var custom = file == null ? null : Sounds[file].GetClip();
                        if (custom != null)
                        {
                            clips[i] = custom;
                        }
                    }
                });
            }
        }

        private static void ForEachSlot(SoundBank bank, Action<DistanceVarity> action)
        {
            var environments = bank.Environments;
            for (var e = 0; environments != null && e < environments.Length; e++)
            {
                var distances = environments[e]?.Clips;
                for (var d = 0; distances != null && d < distances.Length; d++)
                {
                    if (distances[d]?.Clips != null)
                    {
                        action(distances[d]);
                    }
                }
            }
        }
    }

    /// <summary>The player and the bots: runs once for each, right after the game has fetched the movement sounds.</summary>
    public class GearSoundPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(Player).GetMethod("InitAudioController",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        [PatchPostfix]
        private static void Postfix(Player __instance)
        {
            try
            {
                GearSounds.ApplyTo(__instance._playerSounds);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"gear sounds could not be replaced: {ex}");
            }
        }
    }

    /// <summary>Other people's characters in an online raid, which are a different kind of object.</summary>
    public class ObservedGearSoundPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(ObservedPlayerAudioController).GetMethod(nameof(ObservedPlayerAudioController.Initialize),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        [PatchPostfix]
        private static void Postfix(ObservedPlayerAudioController __instance)
        {
            try
            {
                GearSounds.ApplyTo(__instance._playerSounds);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"gear sounds could not be replaced: {ex}");
            }
        }
    }
}
