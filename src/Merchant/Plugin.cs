using System;
using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroMerchant
{
    [BepInPlugin("linygany1.necropolis.merchant", "Торговец Старик", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff;

        void Start()
        {
            Updater.Attach(this, 0.26f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroMerchant] old mod found, not started"); return; }
            OldMan.Patch(new Harmony(Info.Metadata.GUID), this);
            Debug.Log("[NecroMerchant] started " + BuildInfo.Version);
        }

        void Update() { if (!isOff) OldMan.Update(); }
        void LateUpdate() { if (!isOff) OldMan.LateUpdate(); }
    }
}
