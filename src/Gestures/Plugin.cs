using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroGestures
{
    [BepInPlugin("linygany1.necropolis.gestures", "Жесты", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff;

        void Start()
        {
            Updater.Attach(this, 0.54f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroGestures] old mod found, not started"); return; }
            Panel.Key = Config.Bind("Controls", "Panel", KeyCode.F, "Кнопка, которая открывает жесты").Value;
            Gestures.Patch(new Harmony(Info.Metadata.GUID));
            Debug.Log("[NecroGestures] started " + BuildInfo.Version);
        }

        void Update() { if (!isOff) Gestures.Update(); }

        void LateUpdate() { if (!isOff) Gestures.LateUpdate(); }
    }
}
