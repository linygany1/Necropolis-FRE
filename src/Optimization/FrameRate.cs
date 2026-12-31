using HBS;
using Necro;
using UnityEngine;

namespace NecroOptimization
{
    // Игра рисует столько кадров, сколько успевает видеокарта или монитор. На быстром мониторе это 240 и больше,
    // хотя глазу хватает и половины, а шумит компьютер из-за них. Настройку вертикальной синхронизации в игре не меняем.
    static class FrameRate
    {
        public static int Most, Background;
        public static bool HasFocus = true;
        static float nextCheck;
        static bool wasFocused = true;
        static int sync; // какой была синхронизация до того, как окно свернули

        // У хозяина сетевой игры от числа кадров зависит расчёт врагов для всех, поэтому вместе не снижаем.
        static bool Together
        {
            get
            {
                return LazySingletonBehavior<NetworkManager>.HasInstance && LazySingletonBehavior<NetworkManager>.Instance.IsMultiplayer;
            }
        }

        public static void Update()
        {
            bool focused = HasFocus || Background <= 0 || Together;
            if (focused == wasFocused && Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + 1f;
            if (!focused)
            {
                if (wasFocused) sync = QualitySettings.vSyncCount;
                wasFocused = false;
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = Background;
                return;
            }
            if (!wasFocused) QualitySettings.vSyncCount = sync;
            wasFocused = true;
            // С синхронизацией можно рисовать только каждый второй, третий или четвёртый кадр монитора, иначе движение будет неровным.
            if (QualitySettings.vSyncCount > 0)
            {
                int every = Most <= 0 ? 1 : Mathf.Clamp(Mathf.RoundToInt(Screen.currentResolution.refreshRate / (float)Most), 1, 4);
                if (QualitySettings.vSyncCount != every) QualitySettings.vSyncCount = every;
            }
            int limit = Most > 0 ? Most : -1;
            if (Application.targetFrameRate != limit) Application.targetFrameRate = limit;
        }
    }
}
