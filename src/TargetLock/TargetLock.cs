using System.Linq;
using HarmonyLib;
using Necro;

namespace NecroTargetLock
{
    // Камера захватывает врага с большего расстояния: 37,5 метра вместо 30.
    // Саму дальность из таблиц не трогаем: по ней же ищут цель враги. Держится захват, как и раньше, до 60 метров.
    public static class TargetLock
    {
        const float Farther = 1.25f;

        public static void Patch(Harmony harmony)
        {
            // Через этот вариант идут и захват, и переключение на соседнего врага.
            harmony.Patch(AccessTools.GetDeclaredMethods(typeof(ThirdPersonCameraControl))
                .First(m => m.Name == "FindBestTargetableObject" && m.GetParameters().Length == 7), new HarmonyMethod(typeof(TargetLock), "Reach"));
        }

        public static void Reach(ref float acquireRangeScalar) { acquireRangeScalar *= Farther; }
    }
}
