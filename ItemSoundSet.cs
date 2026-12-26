using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using EFT.UI;
using SPTushonka.Reflection.Patching;
using UnityEngine;

namespace SoundReplacer
{
    /// <summary>
    /// Replacement inventory sounds: items\{the game's clip name}.wav, for example mag_plastic_pickup.wav.
    /// Every item sound is asked for by name through two methods, so the custom clip is handed out there and the
    /// game's own list is left alone.
    /// </summary>
    internal static class ItemSoundSet
    {
        private static readonly Dictionary<string, Sound> Sounds = new(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Reported = new(StringComparer.OrdinalIgnoreCase);
        private static bool _namesChecked;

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
                    Sounds[name] = new Sound(name, WavFile.Load(file));
                }
                catch (Exception ex)
                {
                    Plugin.Logger.LogError($"[items] {name}.wav could not be read: {ex.Message}");
                }
            }
            if (HasSounds)
            {
                Plugin.Logger.LogInfo($"[items] loaded {Sounds.Count} sounds");
            }
        }

        /// <summary>The custom clip, or null to let the game use its own.</summary>
        public static AudioClip Find(GUISounds player, string name)
        {
            if (!HasSounds || string.IsNullOrEmpty(name))
            {
                return null;
            }
            CheckNames(player);
            if (!Sounds.TryGetValue(name, out var sound))
            {
                return null;
            }
            var clip = sound.GetClip();
            if (clip != null && Reported.Add(name))
            {
                Plugin.Logger.LogInfo($"[items] custom sound in use: {name}");
            }
            return clip;
        }

        /// <summary>Once, for the log: files whose name the game does not know will never play.</summary>
        private static void CheckNames(GUISounds player)
        {
            var known = _namesChecked ? null : player._itemSounds;
            if (known == null)
            {
                return;
            }
            _namesChecked = true;
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var clip in known.Clips.Where(group => group?.Clips != null).SelectMany(group => group.Clips).Concat(known.LootingClips))
            {
                if (clip != null)
                {
                    names.Add(clip.name);
                }
            }
            foreach (var name in Sounds.Keys.Where(name => !names.Contains(name)))
            {
                Plugin.Logger.LogWarning($"[items] {name}.wav is not used: the game has no item sound with that name");
            }
        }
    }

    /// <summary>Not ItemSounds.GetClip: the compiler copied that method into this one, so a hook on it never fires.</summary>
    public class ItemSoundPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(GUISounds).GetMethod(nameof(GUISounds.GetItemClip), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        [PatchPrefix]
        private static bool Prefix(GUISounds __instance, string soundGroup, EInventorySoundType soundType, ref AudioClip __result)
        {
            try
            {
                var clip = ItemSoundSet.Find(__instance, $"{soundGroup}_{soundType}"); // the name the game looks for
                if (clip == null)
                {
                    return true;
                }
                __result = clip;
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"item sound {soundGroup}_{soundType} could not be replaced: {ex}");
                return true;
            }
        }
    }

    /// <summary>The sounds of searching containers and bodies.</summary>
    public class LootingSoundPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(GUISounds).GetMethod(nameof(GUISounds.GetLootingClip), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        [PatchPostfix]
        private static void Postfix(GUISounds __instance, ref AudioClip __result)
        {
            try
            {
                var clip = __result == null ? null : ItemSoundSet.Find(__instance, __result.name);
                if (clip != null)
                {
                    __result = clip;
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"a looting sound could not be replaced: {ex}");
            }
        }
    }
}
