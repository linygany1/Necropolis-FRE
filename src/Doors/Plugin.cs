using System;
using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroDoors
{
    [BepInPlugin("linygany1.necropolis.doors", "Двери", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff;

        void Start()
        {
            Updater.Attach(this, 0.34f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroDoors] old mod found, not started"); return; }
            // До версии 2.8.0 это было частью мода NecroWorld. Пока он не обновился, этим занимается он.
            isOff = AccessTools.TypeByName("NecroWorld.Doors") != null;
            if (isOff) { Debug.Log("[NecroDoors] waiting for the NecroWorld update"); return; }
            Doors.Patch(new Harmony(Info.Metadata.GUID), this);
            Debug.Log("[NecroDoors] started " + BuildInfo.Version);
        }

        void Update()
        {
            if (isOff) return;
            try { Doors.Update(); }
            catch (Exception e) { Debug.LogError("[NecroDoors] " + e); }
        }
    }
}
