using System;
using System.Reflection;
using EFT;
using JsonType;
using SPTushonka.Reflection.Patching;

namespace SoundReplacer
{
    /// <summary>
    /// Gives items a better fitting group of inventory sounds. The game has splints in "generic", the group of hundreds of
    /// unrelated items, while bandages have their own. The group is a text on the item's template, which all of the
    /// inventory sounds (pick up, drop, use) start from.
    /// </summary>
    public class ItemSoundGroupPatch : ModulePatch
    {
        private static readonly (string id, string group)[] Groups =
        {
            ("544fb3364bdc2d34748b456a", "med_bandage"), // immobilizing splint
            ("5af0454c86f7746bf20992e8", "med_bandage"), // aluminum splint
            ("6937ecf8628ee476240c07cb", "med_bandage"), // TigzResQ splint
        };

        /// <summary>Runs once the templates have come from the server.</summary>
        protected override MethodBase GetTargetMethod() =>
            typeof(ItemTemplates).GetMethod("Init",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        [PatchPostfix]
        private static void Postfix(ItemTemplates __instance)
        {
            try
            {
                var changed = 0;
                foreach (var (id, group) in Groups)
                {
                    var key = new MongoID(id);
                    if (__instance.ContainsKey(key))
                    {
                        __instance[key].ItemSound = group;
                        changed++;
                    }
                }
                Plugin.Logger.LogInfo($"[items] {changed} of {Groups.Length} splints now sound like bandages");
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[items] the splints keep their own sound: {ex}");
            }
        }
    }
}
