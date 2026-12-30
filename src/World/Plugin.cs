using System;
using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroWorld
{
    [BepInPlugin("linygany1.necropolis.world", "Кулаки, двери и Химик", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff, isReady;

        void Start()
        {
            Updater.Attach(this, 0.18f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroWorld] old mod found, not started"); return; }
            Harmony harmony = new Harmony(Info.Metadata.GUID);
            Fists.Patch(harmony);
            Doors.Patch(harmony, this);
            BrazenHead.Patch(harmony, this);
            Shields.Patch(harmony);
            Speech.Patch(harmony, this);
            TestWindow.Patch(harmony);
            TestWindow.Key = Config.Bind("Keys", "TestWindow", KeyCode.F4, "Открыть окно проверки модов").Value;
            gameObject.AddComponent<TestWindow>();
            Debug.Log("[NecroWorld] started " + BuildInfo.Version);
        }

        void Update()
        {
            if (isOff) return;
            try
            {
                if (!isReady)
                {
                    if (Game.Data == null) return;
                    isReady = true;
                    Chemist.Apply();
                }
                Fists.Update();
                Doors.Update();
                BrazenHead.Update();
                Shields.Update();
            }
            catch (Exception e) { Debug.LogError("[NecroWorld] " + e); }
        }
    }
}
