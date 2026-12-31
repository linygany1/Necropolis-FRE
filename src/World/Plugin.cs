using System;
using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroWorld
{
    [BepInPlugin("linygany1.necropolis.world", "Медноголовый", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff;

        void Start()
        {
            Updater.Attach(this, 0.18f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroWorld] old mod found, not started"); return; }
            Harmony harmony = new Harmony(Info.Metadata.GUID);
            BrazenHead.Patch(harmony, this);
            Speech.Patch(harmony, this);
            Phrases.Patch(harmony, this);
            TestWindow.Patch(harmony);
            TestWindow.Key = Config.Bind("Keys", "TestWindow", KeyCode.F4, "Открыть окно проверки модов").Value;
            gameObject.AddComponent<TestWindow>();
            Debug.Log("[NecroWorld] started " + BuildInfo.Version);
        }

        void Update()
        {
            if (isOff) return;
            try { BrazenHead.Update(); }
            catch (Exception e) { Debug.LogError("[NecroWorld] " + e); }
        }

        void LateUpdate() { if (!isOff) BrazenHead.LateUpdate(); }
    }
}
