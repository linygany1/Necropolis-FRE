using System.Linq;
using HarmonyLib;
using Necro;

namespace NecroTargetLock
{
    // С жёлтым посохом телепорта в руке камера захватывает врага с большего расстояния: 36 метров вместо 30.
    // Саму дальность из таблиц не трогаем: по ней же ищут цель враги. Держится захват, как и раньше, до 60 метров.
    public static class TargetLock
    {
        const float Farther = 1.2f;
        const string Staff = "StaffOfInscruitable";
        static readonly string[] Hands = { "j_r_weapon", "j_l_weapon" };

        public static void Patch(Harmony harmony)
        {
            // Через этот вариант идут и захват, и переключение на соседнего врага.
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(ThirdPersonCameraControl))
                .First(m => m.Name == "FindBestTargetableObject" && m.GetParameters().Length == 7), new HarmonyMethod(typeof(TargetLock), "Reach"));
        }

        public static void Reach(ThirdPersonCameraControl __instance, ref float acquireRangeScalar)
        {
            if (HoldsStaff(__instance.CharacterActor)) acquireRangeScalar *= Farther;
        }

        static bool HoldsStaff(Actor hero)
        {
            Inventory bag = hero == null ? null : Inventory.Get(hero.gameObject, true);
            if (bag == null) return false;
            foreach (string hand in Hands)
            {
                Equippable held = bag.GetActiveEquippedFromBone(hand, true);
                if (held != null && held.ItemDef != null && held.ItemDef.id == Staff) return true;
            }
            return false;
        }
    }
}
