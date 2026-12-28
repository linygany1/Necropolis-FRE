using BepInEx;
using NecroMods;
using UnityEngine;

namespace NecroStaffs
{
    [BepInPlugin("linygany1.necropolis.staffs", "Посохи", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        void Start()
        {
            Updater.Attach(this, 0.06f);
            if (Game.HasOldMod()) { Debug.LogError("[NecroStaffs] old mod found, not started"); return; }
            StaffPowers.Key = Config.Bind("Keys", "Ability", KeyCode.T, "Способность посоха, который в руке").Value;
            StaffPowers.TestKey = Config.Bind("Keys", "DropAll", KeyCode.F8, "Уронить под ноги все посохи (для проверки)").Value;
            gameObject.AddComponent<StaffPowers>();
            Debug.Log("[NecroStaffs] started " + BuildInfo.Version);
        }
    }
}
