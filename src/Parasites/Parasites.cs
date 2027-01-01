using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HBS;
using Necro;
using UnityEngine;

namespace NecroParasites
{
    // Паразиты, бегающие пирамидки, игра подселяет к игроку без конца, и на них можно стоять и копить гемы.
    // Здесь у каждой комнаты свой запас: 10 с красным наконечником, они роняют гемы, и 20 простых, считая взрывных.
    // Кончился запас, новых в ней не будет.
    // Сколько их бегает одновременно и как часто они приходят, по-прежнему решает сама игра.
    // Считает тот, у кого идёт расчёт врагов: в одиночной игре сам игрок, в сетевой хозяин.
    public static class Parasites
    {
        const string Red = "ScroungeFull", Any = "Scrounge";
        const int MostRed = 10, MostPlain = 20;

        class Stock { public int Red, Plain; }

        static readonly Dictionary<Necropoloid.Cell, Stock> rooms = new Dictionary<Necropoloid.Cell, Stock>();
        static readonly Dictionary<Actor, Necropoloid.Cell> homes = new Dictionary<Actor, Necropoloid.Cell>();
        static Necropoloid world;

        public static void Patch(Harmony harmony)
        {
            Type me = typeof(Parasites);
            harmony.Patch(AccessTools.Method(typeof(ActorManager), "Spawn", new[] { typeof(string), typeof(int), typeof(Actor.Faction), typeof(Vector3), typeof(Quaternion), typeof(Action<Actor>) }),
                new HarmonyMethod(me, "Spawn"));
            harmony.Patch(AccessTools.Constructor(typeof(SessionDataActor), new[] { typeof(Actor), typeof(bool) }), null, new HarmonyMethod(me, "Saved"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "Despawn"), new HarmonyMethod(me, "Despawn"));
        }

        // Сюда приходит только новый враг. Тех, кто был в комнате до её выгрузки, игра возвращает иначе, второй раз они не считаются.
        public static bool Spawn(string actorDefId, Vector3 position, ref Action<Actor> callback)
        {
            if (actorDefId == null || !actorDefId.StartsWith(Any) || !LazySingletonBehavior<NetworkManager>.Instance.IsSimulationServer) return true;
            Necropoloid current = LazySingletonBehavior<NecropoloidSingleton>.Instance.Necropoloid;
            if (current != world) { rooms.Clear(); homes.Clear(); world = current; } // новый забег
            Necropoloid.Cell room = current == null ? null : current.GetCellFromPosition(position);
            if (room == null) return true;
            Stock stock;
            if (!rooms.TryGetValue(room, out stock)) rooms[room] = stock = new Stock();
            bool isRed = actorDefId == Red;
            if (isRed ? stock.Red >= MostRed : stock.Plain >= MostPlain) return false;
            if (isRed) stock.Red++; else stock.Plain++;
            callback += delegate(Actor parasite) { if (parasite != null) homes[parasite] = room; };
            return true;
        }

        // Паразит уходит вместе с комнатой и вернётся с ней же.
        public static void Saved(Actor __0) { if (__0 != null) homes.Remove(__0); }

        // Далёких лишних паразитов игра убирает сама. Игрок их не убивал, поэтому место возвращается комнате.
        public static void Despawn(Actor __instance)
        {
            Necropoloid.Cell room;
            if (!homes.TryGetValue(__instance, out room)) return;
            homes.Remove(__instance);
            Stock stock;
            if (!__instance.IsAlive || __instance.ActorDef == null || !rooms.TryGetValue(room, out stock)) return;
            if (__instance.ActorDef.id == Red) stock.Red--; else stock.Plain--;
        }
    }
}
