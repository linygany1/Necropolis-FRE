using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroTargetLock
{
    [BepInPlugin("linygany1.necropolis.targetlock", "Захват цели", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        void Start()
        {
            Updater.Attach(this, 0.42f);
            if (Game.HasOldMod()) { Debug.LogError("[NecroTargetLock] old mod found, not started"); return; }
            TargetLock.Patch(new Harmony(Info.Metadata.GUID));
            Debug.Log("[NecroTargetLock] started " + BuildInfo.Version);
        }
    }
}
