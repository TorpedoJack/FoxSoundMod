using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SoundReplacer
{
    /// <summary>
    /// Empty casings hitting the ground: casings\{size}\{surface}_{number}.wav, for example casings\556mm\concrete_1.wav.
    /// The game has one sound bank for each size and surface, shared by all guns, so the banks are changed in memory for everyone.
    /// </summary>
    internal static class CasingSounds
    {
        private static readonly string[] Sizes = { "9mm", "556mm", "12cal", "Heavy" };
        private static readonly string[] Surfaces = { "Concrete", "Metal", "Soil", "Wood", "Plastic" };

        /// <summary>The game's name for a bank, such as Shell556mmConcrete -> the sounds to use.</summary>
        private static readonly Dictionary<string, List<Sound>> Sounds = new();
        private static readonly List<(SoundBank bank, List<Sound> sounds)> Edited = new();

        public static void Load(string path)
        {
            var wanted = new List<(string file, string bank)>();
            foreach (var size in Sizes)
            {
                var folder = Path.Combine(path, size);
                foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder, "*.wav").OrderBy(f => f, StringComparer.OrdinalIgnoreCase) : Enumerable.Empty<string>())
                {
                    var name = Path.GetFileNameWithoutExtension(file).Split('_')[0];
                    var surface = Array.Find(Surfaces, known => known.Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (surface == null)
                    {
                        Plugin.Logger.LogWarning($"[casings] {size}\\{Path.GetFileName(file)} ignored: the name must start with {string.Join(", ", Surfaces).ToLowerInvariant()}");
                        continue;
                    }
                    wanted.Add((file, $"Shell{size}{surface}"));
                }
            }
            var sounds = Sound.FromFiles(wanted.Select(x => x.file).ToList(), "casings");
            foreach (var group in wanted.Where(x => sounds.ContainsKey(x.file)).GroupBy(x => x.bank))
            {
                Sounds[group.Key] = group.Select(x => sounds[x.file]).ToList();
            }
            if (Sounds.Count > 0)
            {
                Plugin.Logger.LogInfo($"[casings] loaded {sounds.Count} sounds for {Sounds.Count} of {Sizes.Length * Surfaces.Length} kinds");
            }
        }

        /// <summary>The game can load the banks again for a later raid, so this is called every time it does.</summary>
        public static void ApplyTo(EFT.WeaponSounds banks)
        {
            if (Sounds.Count == 0)
            {
                return;
            }
            if (banks == null)
            {
                Plugin.Logger.LogWarning("[casings] the game has no casing sounds loaded, nothing replaced");
                return;
            }
            Edited.RemoveAll(known => known.bank == null);
            var replaced = 0;
            foreach (var (name, sounds) in Sounds)
            {
                var bank = typeof(EFT.WeaponSounds).GetProperty(name)?.GetValue(banks) as SoundBank;
                if (bank == null)
                {
                    Plugin.Logger.LogWarning($"[casings] the game has no {name}");
                    continue;
                }
                if (Edited.Exists(known => known.bank == bank))
                {
                    continue;
                }
                Replace(bank, sounds);
                bank._clipLiength = Math.Max(bank._clipLiength, sounds.Max(sound => sound.Seconds));
                bank._maxClipsCount = 0; // counted again by the game on first use
                bank.LoadAudioData(); // one extra user: a bank empties its clips when the last user is gone
                Edited.Add((bank, sounds));
                replaced++;
            }
            if (replaced > 0)
            {
                Plugin.Logger.LogInfo($"[casings] {replaced} kinds replaced");
            }
        }

        /// <summary>After an audio engine reset: puts the newly made clips in place of the emptied ones.</summary>
        public static void Refresh()
        {
            Edited.RemoveAll(known => known.bank == null);
            Edited.ForEach(known => Replace(known.bank, known.sounds));
        }

        private static void Replace(SoundBank bank, List<Sound> sounds)
        {
            // These banks use only the first slot: no indoor version and no distances.
            bank.Environments[0].Clips[0].Clips = new Il2CppReferenceArray<AudioClip>(sounds.Select(sound => sound.GetClip()).ToArray());
        }
    }

    /// <summary>Loads the object that holds the casing sounds, before a raid.</summary>
    public class CasingSoundPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(BetterAudio).GetMethod("LoadSoundBundles",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        [PatchPostfix]
        private static void Postfix(BetterAudio __instance)
        {
            try
            {
                CasingSounds.ApplyTo(__instance.MiscCollisionSounds);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"casing sounds could not be replaced: {ex}");
            }
        }
    }
}
