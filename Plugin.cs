using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SoundReplacer
{
    [BepInDependency("com.sptushonka.core")]
    [BepInPlugin("com.fox.foxsoundmod", "Fox-FoxSoundMod", "4.0.0")]
    public class Plugin : BasePlugin
    {
        public static ManualLogSource Logger { get; private set; }

        /// <summary>Weapon prefab name -> its replacement sounds.</summary>
        internal static readonly Dictionary<string, WeaponSounds> Weapons = new();

        public override void Load()
        {
            Logger = Log;
            var folder = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            var root = Path.Combine(folder, "weapons");

            // The prefab name, not the bank, tells guns apart (the M16s share the M4A1's bank).
            LoadGunList(Path.Combine(folder, "guns.txt"), root);

            TryLoad("grenades", path => GrenadeSounds.Load(Path.Combine(folder, "grenades.txt"), path));
            TryLoad("ui", path => MenuSounds.Load(path));
            TryLoad("items", path => ItemSoundSet.Load(path));
            TryLoad("gear", path => GearSounds.Load(path));
            TryLoad("aiming", path => AimingSounds.Load(path));
            TryLoad("casings", path => CasingSounds.Load(path));
            TryLoad("music", path => MenuMusic.Load(this, path));

            void TryLoad(string name, Action<string> load)
            {
                try
                {
                    load(Path.Combine(folder, name));
                }
                catch (Exception ex)
                {
                    Log.LogError($"[{name}] could not be loaded: {ex}");
                }
            }

            // One at a time: if a game update breaks one hook, the other still works.
            foreach (var patch in new ModulePatch[]
            {
                new WeaponSoundInitPatch(), new MenuSoundPatch(), new AudioResetPatch(), new FirstShotPatch(),
                new ItemSoundPatch(), new LootingSoundPatch(), new GearSoundPatch(), new ObservedGearSoundPatch(),
                new MenuMusicStartPatch(), new MenuMusicStopPatch(), new GrenadeHandsPatch(), new ExplosionPatch(), new AimingSoundPatch(),
                new CasingSoundPatch(), new ItemSoundGroupPatch()
            })
            {
                try
                {
                    patch.Enable();
                }
                catch (Exception ex)
                {
                    Log.LogError($"{patch.GetType().Name} could not be enabled: {ex.GetBaseException().Message}");
                }
            }
            Log.LogInfo("Ready");
        }

        private void LoadGunList(string list, string root)
        {
            if (!File.Exists(list))
            {
                Log.LogError($"{list} is missing, so no gun sounds are replaced");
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
                    continue; // this gun keeps its original sounds
                }
                if (!folders.TryGetValue(parts[1], out var sounds))
                {
                    folders[parts[1]] = sounds = new WeaponSounds(parts[1], path);
                }
                Weapons[parts[0]] = sounds;
            }
            Log.LogInfo($"{Weapons.Count} guns have a sound folder");
            foreach (var path in Directory.Exists(root) ? Directory.GetDirectories(root) : Array.Empty<string>())
            {
                if (!folders.ContainsKey(Path.GetFileName(path)))
                {
                    Log.LogWarning($"weapons\\{Path.GetFileName(path)} is not used: guns.txt has no gun with that folder");
                }
            }
        }
    }

    /// <summary>
    /// InitInternal picks the active bank and loads it as its last steps, so the banks are swapped before it runs.
    /// It runs for every weapon in anyone's hands, bots included.
    /// </summary>
    public class WeaponSoundInitPatch : ModulePatch
    {
        private static readonly HashSet<string> Reported = new();

        protected override MethodBase GetTargetMethod() =>
            typeof(WeaponSoundPlayer).GetMethod("InitInternal",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        internal static string WeaponName(BaseSoundPlayer player)
        {
            var name = player.gameObject.name;
            var clone = name.IndexOf("(Clone)", StringComparison.Ordinal);
            return (clone >= 0 ? name.Substring(0, clone) : name).Trim();
        }

        [PatchPrefix]
        private static void Prefix(WeaponSoundPlayer __instance)
        {
            try
            {
                var name = WeaponName(__instance);
                var known = Plugin.Weapons.TryGetValue(name, out var sounds);
                if (Reported.Add(name))
                {
                    Plugin.Logger.LogInfo($"weapon in use: {name}{(known ? " (has a sound folder)" : "")}");
                }
                if (known && sounds.HasSounds)
                {
                    sounds.ApplyTo(__instance);
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"sounds could not be replaced: {ex}");
            }
        }
    }

    /// <summary>Unity calls this after every audio engine reset, which empties the clips a mod made.</summary>
    public class AudioResetPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(AudioSettings).GetMethod("InvokeOnAudioConfigurationChanged",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        [PatchPostfix]
        private static void Postfix()
        {
            try
            {
                var timer = Stopwatch.StartNew();
                var players = new Dictionary<string, List<WeaponSoundPlayer>>();
                foreach (var found in Resources.FindObjectsOfTypeAll(Il2CppType.Of<WeaponSoundPlayer>()))
                {
                    var player = found.TryCast<WeaponSoundPlayer>();
                    if (player == null)
                    {
                        continue;
                    }
                    var name = WeaponSoundInitPatch.WeaponName(player);
                    if (!players.TryGetValue(name, out var list))
                    {
                        players[name] = list = new List<WeaponSoundPlayer>();
                    }
                    list.Add(player);
                }
                // A folder can serve more than one gun, so the players are grouped by folder.
                var used = Plugin.Weapons.Where(gun => gun.Value.InUse).GroupBy(gun => gun.Value, gun => gun.Key)
                    .ToDictionary(guns => guns.Key, guns => guns.Where(players.ContainsKey).SelectMany(name => players[name]).ToList());
                var gone = used.Where(gun => gun.Value.Count == 0).Select(gun => gun.Key).ToList();
                var unneeded = gone.SelectMany(sounds => sounds.Sounds).ToHashSet();
                unneeded.ExceptWith(used.Keys.Except(gone).Concat(GrenadeSounds.InUse).SelectMany(sounds => sounds.Sounds));

                var old = Sound.RemakeAll(unneeded);
                foreach (var (sounds, list) in used)
                {
                    if (list.Count == 0)
                    {
                        sounds.Release();
                    }
                    else
                    {
                        sounds.Refresh(list);
                    }
                }
                GearSounds.Refresh();
                GrenadeSounds.Refresh();
                AimingSounds.Refresh();
                CasingSounds.Refresh();
                foreach (var clip in old)
                {
                    Object.Destroy(clip);
                }
                FirstShotPatch.Reported.Clear();
                Plugin.Logger.LogInfo($"audio engine reset: {old.Count} custom sounds replaced, {used.Count - gone.Count} guns in use, {gone.Count} no longer, {timer.ElapsedMilliseconds} ms");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"custom sounds could not be restored after an audio engine reset: {ex}");
            }
            try
            {
                MenuMusic.OnAudioReset();
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"menu music could not be restored after an audio engine reset: {ex}");
            }
        }
    }

    /// <summary>Changes nothing. Logs the state of the custom sounds at a gun's first shot, to tell why one is silent.</summary>
    public class FirstShotPatch : ModulePatch
    {
        internal static readonly HashSet<string> Reported = new();

        protected override MethodBase GetTargetMethod() =>
            typeof(WeaponSoundPlayer).GetMethod("FireBullet",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        [PatchPostfix]
        private static void Postfix(WeaponSoundPlayer __instance)
        {
            try
            {
                var name = WeaponSoundInitPatch.WeaponName(__instance);
                if (Plugin.Weapons.TryGetValue(name, out var sounds) && sounds.HasSounds && Reported.Add(name))
                {
                    Plugin.Logger.LogInfo($"[{sounds.Folder}] first shot: {sounds.DescribeActive(__instance)}");
                }
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"first shot could not be checked: {ex.Message}");
            }
        }
    }
}
