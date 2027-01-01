using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroOptimization
{
    [BepInPlugin("linygany1.necropolis.optimization", "Оптимизация", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff;

        void Start()
        {
            Updater.Attach(this, 0.46f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroOptimization] old mod found, not started"); return; }
            FrameRate.Most = Config.Bind("Graphics", "MaxFps", 120, "Больше кадров в секунду игра не рисует. 0: без ограничения").Value;
            FrameRate.Background = Config.Bind("Graphics", "BackgroundFps", 30, "Кадров в секунду, пока окно игры свёрнуто или не в фокусе. 0: не снижать").Value;
            Harmony harmony = new Harmony(Info.Metadata.GUID);
            Cleaning.Patch(harmony);
            OldLoot.Patch(harmony);
            Debug.Log("[NecroOptimization] started " + BuildInfo.Version);
        }

        void OnApplicationFocus(bool has) { FrameRate.HasFocus = has; }

        void Update()
        {
            if (isOff) return;
            FrameRate.Update();
            Cleaning.Update();
            OldLoot.Update();
        }
    }
}
