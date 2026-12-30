using System;
using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroShields
{
    [BepInPlugin("linygany1.necropolis.shields", "Щиты Нагуалей", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff;

        void Start()
        {
            Updater.Attach(this, 0.22f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroShields] old mod found, not started"); return; }
            // В версии 2.5.0 щиты были частью мода NecroWorld. Пока он не обновился, щитами занимается он.
            isOff = AccessTools.TypeByName("NecroWorld.Shields") != null;
            if (isOff) { Debug.Log("[NecroShields] waiting for the NecroWorld update"); return; }
            Shields.Patch(new Harmony(Info.Metadata.GUID));
            Debug.Log("[NecroShields] started " + BuildInfo.Version);
        }

        void Update()
        {
            if (isOff) return;
            try { Shields.Update(); }
            catch (Exception e) { Debug.LogError("[NecroShields] " + e); }
        }
    }
}
