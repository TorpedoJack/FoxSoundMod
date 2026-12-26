using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EFT;
using Il2CppInterop.Runtime;
using Il2CppSystems.Effects;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SoundReplacer
{
    /// <summary>
    /// Explosions and the sounds of grenades in the hands. grenades.txt says which folder each one uses.
    /// The game has no explosion sound per grenade: an explosion is a named effect, and each effect has a sound bank
    /// with the same layout as a gun's. Grenades with the same bank therefore always sound the same.
    /// </summary>
    internal static class GrenadeSounds
    {
        /// <summary>Grenade prefab name -> its handling sounds.</summary>
        private static readonly Dictionary<string, WeaponSounds> Hands = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Sound bank name -> the explosion to use instead.</summary>
        private static readonly Dictionary<string, WeaponSounds> Explosions = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Folders some grenade object may be using.</summary>
        public static IEnumerable<WeaponSounds> InUse => Hands.Values.Concat(Explosions.Values).Distinct().Where(sounds => sounds.InUse);

        public static void Load(string list, string root)
        {
            if (!File.Exists(list))
            {
                Plugin.Logger.LogWarning($"{list} is missing, so no grenade sounds are replaced");
                return;
            }
            var folders = new Dictionary<string, WeaponSounds>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(list))
            {
                var parts = line.Split('=', 2, StringSplitOptions.TrimEntries);
                if (line.StartsWith('#') || parts.Length < 2)
                {
                    continue;
                }
                var path = Path.Combine(root, parts[1]);
                if (!Directory.Exists(path))
                {
                    continue; // keeps its original sounds
                }
                if (!folders.TryGetValue(parts[1], out var sounds))
                {
                    folders[parts[1]] = sounds = new WeaponSounds(parts[1], path);
                }
                (parts[0].StartsWith("weapon_", StringComparison.OrdinalIgnoreCase) ? Hands : Explosions)[parts[0]] = sounds;
            }
            Plugin.Logger.LogInfo($"grenades: {Hands.Count} with handling sounds, {Explosions.Count} explosions");
        }

        public static void ApplyTo(BaseSoundPlayer player)
        {
            if (Hands.Count > 0 && Hands.TryGetValue(WeaponSoundInitPatch.WeaponName(player), out var sounds) && sounds.HasSounds)
            {
                sounds.ApplyHandling(player);
            }
        }

        public static void ApplyTo(Effects effects)
        {
            var list = effects.EffectsArray;
            for (var i = 0; Explosions.Count > 0 && list != null && i < list.Length; i++)
            {
                var bank = list[i]?.Sound;
                if (bank != null && Explosions.TryGetValue(bank.name, out var sounds) && sounds.HasSounds)
                {
                    var copy = sounds.CopyOf(bank);
                    if (copy != null)
                    {
                        list[i].Sound = copy;
                    }
                }
            }
        }

        /// <summary>After an audio engine reset: puts the newly made clips in place of the emptied ones.</summary>
        public static void Refresh()
        {
            var used = InUse.ToHashSet();
            if (used.Count == 0)
            {
                return;
            }
            var players = new Dictionary<WeaponSounds, List<BaseSoundPlayer>>();
            foreach (var found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<BaseSoundPlayer>()))
            {
                var player = found.TryCast<BaseSoundPlayer>();
                // Not the ones that were never in hands: they get their sounds when they are.
                if (player != null && Hands.TryGetValue(WeaponSoundInitPatch.WeaponName(player), out var sounds) && used.Contains(sounds))
                {
                    if (!players.TryGetValue(sounds, out var list))
                    {
                        players[sounds] = list = new List<BaseSoundPlayer>();
                    }
                    list.Add(player);
                }
            }
            foreach (var sounds in used)
            {
                sounds.Refresh(players.TryGetValue(sounds, out var list) ? list : new List<BaseSoundPlayer>());
            }
        }
    }

    /// <summary>Runs for everything held in the hands, also by bots. Guns are left to WeaponSoundInitPatch.</summary>
    public class GrenadeHandsPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(BaseSoundPlayer).GetMethod("InitInternal",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        [PatchPrefix]
        private static void Prefix(BaseSoundPlayer __instance)
        {
            try
            {
                GrenadeSounds.ApplyTo(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"grenade sounds could not be replaced: {ex}");
            }
        }
    }

    /// <summary>The object with all explosions and bullet impacts is made once per raid. It reads a bank only when it plays it.</summary>
    public class ExplosionPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(Effects).GetMethod("Awake",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        [PatchPostfix]
        private static void Postfix(Effects __instance)
        {
            try
            {
                GrenadeSounds.ApplyTo(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"explosion sounds could not be replaced: {ex}");
            }
        }
    }
}
