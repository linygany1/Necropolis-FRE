using System;
using BepInEx;
using HarmonyLib;
using Necro;
using NecroMods;
using UnityEngine;

namespace NecroCrossbows
{
    [BepInPlugin("linygany1.necropolis.crossbows", "Арбалеты", BuildInfo.Version)]
    public class Plugin : BaseUnityPlugin
    {
        Banner banner;
        KeyCode testKey;
        bool isOff, isReady;

        void Start()
        {
            Updater.Attach(this, 0.10f);
            isOff = Game.HasOldMod();
            if (isOff) { Debug.LogError("[NecroCrossbows] old mod found, not started"); return; }
            testKey = Config.Bind("Keys", "DropAll", KeyCode.F8, "Уронить вокруг героя все арбалеты (для проверки)").Value;
            banner = Banner.Create(gameObject, 0.82f);
            Crossbow.Say = delegate(string text) { banner.Say(text); };
            new Harmony(Info.Metadata.GUID).Patch(typeof(Actor).GetMethod("ApplyHitDamage"),
                new HarmonyMethod(typeof(Crossbow).GetMethod("ScaleDamage")));
            Debug.Log("[NecroCrossbows] started " + BuildInfo.Version);
        }

        // Выстрел происходит между Update и LateUpdate, поэтому нужны оба.
        void Update()
        {
            Tick();
            if (isReady && Input.GetKeyDown(testKey)) DropAll();
        }

        void LateUpdate() { Tick(); }

        void Tick()
        {
            if (isOff) return;
            try
            {
                if (!isReady)
                {
                    if (Game.Data == null) return;
                    isReady = true;
                    Crossbow.Apply(Game.Data);
                }
                Crossbow.Update();
            }
            catch (Exception e) { Debug.LogError("[NecroCrossbows] " + e); }
        }

        static readonly string[] All = { "MagicCrossbow", "FireMagicCrossbow", "IceMagicCrossbow", "PoisonMagicCrossbow",
            "ArcaneMagicCrossbow", "SporeMagicCrossbow", "GhostMagicCrossbow", "GrineMagicCrossbow", "Flameburster", "Mortar" };

        void DropAll()
        {
            if (!ThirdPersonCameraControl.HasInstance) return;
            Actor actor = ThirdPersonCameraControl.Instance.CharacterActor;
            if (actor == null || !actor.IsAlive) return;
            // Кругом, чтобы было удобно брать нужный. Где мешает стена или обрыв, там под ноги.
            for (int i = 0; i < All.Length; i++)
            {
                Vector3 side = Quaternion.Euler(0f, 360f * i / All.Length, 0f) * Vector3.forward * 1.8f;
                Vector3 chest = actor.Position + Vector3.up;
                int world = 1 << LayerMask.NameToLayer("World");
                bool free = !Physics.Raycast(chest, side, side.magnitude, world) && Physics.Raycast(chest + side, Vector3.down, 1.8f, world);
                ItemDrop.DeferItemDrop(actor.Position + (free ? side : Vector3.zero), actor.transform.rotation,
                    Game.Data.Items.Get(All[i]).CreateItem(), (ItemDrop.ItemDropType)3, false, true, null);
            }
            banner.Say("Арбалеты вокруг");
            Debug.Log("[NecroCrossbows] test crossbows dropped");
        }
    }
}
