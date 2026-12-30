using System;
using BepInEx;
using HarmonyLib;
using NecroMods;
using UnityEngine;

namespace NecroChemist
{
    [BepInPlugin("linygany1.necropolis.chemist", "Химик", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff, isReady;

        void Start()
        {
            Updater.Attach(this, 0.38f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroChemist] old mod found, not started"); return; }
            // До версии 2.8.0 это было частью мода NecroWorld. Пока он не обновился, этим занимается он.
            isOff = AccessTools.TypeByName("NecroWorld.Chemist") != null;
            if (isOff) { Debug.Log("[NecroChemist] waiting for the NecroWorld update"); return; }
            Debug.Log("[NecroChemist] started " + BuildInfo.Version);
        }

        // Таблицы игры загружаются не сразу.
        void Update()
        {
            if (isOff || isReady || Game.Data == null) return;
            isReady = true;
            try { Chemist.Apply(); }
            catch (Exception e) { Debug.LogError("[NecroChemist] " + e); }
        }
    }
}
