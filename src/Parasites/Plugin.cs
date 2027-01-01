using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroParasites
{
    [BepInPlugin("linygany1.necropolis.parasites", "Паразиты", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        void Start()
        {
            Updater.Attach(this, 0.5f);
            if (Game.HasOldMod()) { Debug.LogError("[NecroParasites] old mod found, not started"); return; }
            Parasites.Patch(new Harmony(Info.Metadata.GUID));
            Debug.Log("[NecroParasites] started " + BuildInfo.Version);
        }
    }
}
