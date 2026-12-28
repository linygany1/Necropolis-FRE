using System;
using BepInEx;
using NecroMods;
using UnityEngine;

namespace NecroStamina
{
    [BepInPlugin("linygany1.necropolis.stamina", "Запас сил", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        bool isOff, isReady;

        void Start()
        {
            Updater.Attach(this, 0.14f);
            isOff = Game.HasOldMod();
            if (isOff) Debug.LogError("[NecroStamina] old mod found, not started");
            else Debug.Log("[NecroStamina] started " + BuildInfo.Version);
        }

        void LateUpdate()
        {
            if (isOff) return;
            try
            {
                if (!isReady)
                {
                    if (Game.Data == null) return;
                    isReady = true;
                    StaminaGrowth.Apply(Game.Data);
                }
                StaminaGrowth.Update();
            }
            catch (Exception e) { Debug.LogError("[NecroStamina] " + e); }
        }
    }
}
