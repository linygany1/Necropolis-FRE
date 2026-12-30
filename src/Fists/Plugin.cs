using System;
using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroFists
{
    [BepInPlugin("linygany1.necropolis.fists", "Кулаки", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff;

        void Start()
        {
            Updater.Attach(this, 0.3f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroFists] old mod found, not started"); return; }
            // До версии 2.8.0 это было частью мода NecroWorld. Пока он не обновился, этим занимается он.
            isOff = AccessTools.TypeByName("NecroWorld.Fists") != null;
            if (isOff) { Debug.Log("[NecroFists] waiting for the NecroWorld update"); return; }
            Fists.Patch(new Harmony(Info.Metadata.GUID));
            Debug.Log("[NecroFists] started " + BuildInfo.Version);
        }

        void Update()
        {
            if (isOff) return;
            try { Fists.Update(); }
            catch (Exception e) { Debug.LogError("[NecroFists] " + e); }
        }
    }
}
