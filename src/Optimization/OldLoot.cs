using System;
using System.Collections.Generic;
using HarmonyLib;
using HBS;
using HBS.Pooling;
using Necro;
using NecroMods;
using UnityEngine;

namespace NecroOptimization
{
    // Оружие и щиты, выпавшие с врагов, лежат на полу до конца забега. Каждая такая вещь это модель, столкновения и свечение,
    // и к третьему уровню их набираются десятки. Если за десять минут вещь никто не взял, она исчезает.
    // То, что положил сам игрок, и то, что лежало в сундуках, не трогаем. Убирает хозяин игры, у остальных вещь пропадает следом.
    static class OldLoot
    {
        public static float Keep = 600f;  // секунд
        const float Near = 6f;            // вещь рядом с героем подождёт, пока он отойдёт

        class Record { public string Id; public Vector3 Place; public float Since; }

        static readonly Field<ItemDrop, Item> Content = new Field<ItemDrop, Item>("item");
        static readonly HashSet<Item> falling = new HashSet<Item>();                       // уже выпали, но ещё не появились
        static readonly Dictionary<ItemDrop, float> lying = new Dictionary<ItemDrop, float>(); // когда выпали
        static readonly List<Record> stored = new List<Record>();                          // остались в выгруженных комнатах
        static readonly List<ItemDrop> gone = new List<ItemDrop>();
        static bool isLoot;
        static float nextCheck;
        static Necropoloid world;

        public static void Patch(Harmony harmony)
        {
            Type me = typeof(OldLoot);
            harmony.Patch(AccessTools.Method(typeof(Actor), "DropLoot"), new HarmonyMethod(me, "LootBegin"), null, null, new HarmonyMethod(me, "LootEnd"), null);
            harmony.Patch(AccessTools.Method(typeof(ItemDrop), "DeferItemDrop", new[] { typeof(Vector3), typeof(Quaternion), typeof(Item), typeof(ItemDrop.ItemDropType), typeof(bool), typeof(bool), typeof(Action<ItemDrop>) }),
                new HarmonyMethod(me, "Falls"));
            harmony.Patch(AccessTools.Method(typeof(ItemDrop), "DropItem"), null, new HarmonyMethod(me, "Lies"));
            harmony.Patch(AccessTools.Method(typeof(ItemDrop), "OnDestroy"), new HarmonyMethod(me, "Leaves"));
            harmony.Patch(AccessTools.Method(typeof(ItemDrop), "PickedUp"), new HarmonyMethod(me, "Taken"));
        }

        public static void LootBegin() { isLoot = true; }
        public static void LootEnd() { isLoot = false; }

        public static void Falls(Item item)
        {
            if (isLoot && item != null && item.def != null && (item.def.kind == ItemDef.Kind.Weapon || item.def.kind == ItemDef.Kind.Ranged || item.def.kind == ItemDef.Kind.Shield)) falling.Add(item);
        }

        public static void Lies(ItemDrop __instance, Vector3 position, Item itemToDrop, ItemDrop.ItemDropType dropType)
        {
            lying.Remove(__instance);
            if (itemToDrop == null || itemToDrop.def == null) return;
            if (falling.Remove(itemToDrop)) { lying[__instance] = Time.time; return; }
            if (dropType != ItemDrop.ItemDropType.LOAD) return;
            // Комната вернулась вместе с вещами. Отсчёт идёт с того времени, когда вещь выпала.
            for (int i = 0; i < stored.Count; i++)
            {
                if (stored[i].Id != itemToDrop.def.id || (stored[i].Place - position).sqrMagnitude > 0.25f) continue;
                lying[__instance] = stored[i].Since;
                stored.RemoveAt(i);
                return;
            }
        }

        public static void Taken(ItemDrop __instance) { lying.Remove(__instance); }

        // Сюда попадают вещи из выгруженной комнаты.
        public static void Leaves(ItemDrop __instance)
        {
            float since;
            if (!lying.TryGetValue(__instance, out since)) return;
            lying.Remove(__instance);
            Item item = Content.Get(__instance);
            if (item != null && item.def != null) stored.Add(new Record { Id = item.def.id, Place = __instance.transform.position, Since = since });
        }

        public static void Update()
        {
            if (Time.time < nextCheck) return;
            nextCheck = Time.time + 5f;
            Necropoloid current = LazySingletonBehavior<NecropoloidSingleton>.HasInstance ? LazySingletonBehavior<NecropoloidSingleton>.Instance.Necropoloid : null;
            if (current != world) { stored.Clear(); falling.Clear(); world = current; } // новый забег
            if (lying.Count == 0 || !LazySingletonBehavior<NetworkManager>.Instance.IsSimulationServer) return;
            foreach (KeyValuePair<ItemDrop, float> pair in lying)
                if (pair.Key == null || Time.time - pair.Value > Keep && !IsNearHero(pair.Key.transform.position)) gone.Add(pair.Key);
            foreach (ItemDrop drop in gone)
            {
                lying.Remove(drop);
                if (drop == null) continue;
                Debug.Log("[NecroOptimization] old loot removed: " + Content.Get(drop).def.id);
                drop.gameObject.Despawn();
            }
            gone.Clear();
        }

        static bool IsNearHero(Vector3 place)
        {
            foreach (Actor actor in LazySingletonBehavior<ActorManager>.Instance.Actors)
                if (actor != null && actor.IsPlayer && (actor.Position - place).sqrMagnitude < Near * Near) return true;
            return false;
        }
    }
}
