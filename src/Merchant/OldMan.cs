using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using HBS;
using HBS.Net;
using HBS.Pooling;
using HBS.Util;
using Necro;
using Necro.FX;
using Necro.Signaling;
using Necro.UI;
using NecroMods;
using UnityEngine;

namespace NecroMerchant
{
    // Торговец Старик. Если герой его ударит, подстрелит или кинет в него бомбу, он ворчит, грозит посохом
    // и пропадает в дыму, как Бандит с украденным. Замечает нападение тот, кто ведёт игру, и сообщает остальным.
    public static class OldMan
    {
        const string Id = "OldManNormal";
        const string Voice = "dorman_play_StartVO"; // его собственный голос
        const string Thief = "ab-bandit-base";  // отсюда берём дым
        const float BombRadius = 2.5f;          // бомба, взорвавшаяся не дальше этого, тоже нападение
        const float Loudness = 1.8f;
        const float ThreatTime = 1.7f, FadeTime = 1f; // Бандит растворяется столько же
        const byte Mark = 178;

        static readonly Field<WeaponBody, bool> Striking = new Field<WeaponBody, bool>("striking");
        static readonly Field<ActorFXGroup, GameObject> Smoke = new Field<ActorFXGroup, GameObject>("fleeVanishFXPrefab");
        static readonly Field<RxItemPurchaseMenu, bool> Trading = new Field<RxItemPurchaseMenu, bool>("inUse");
        static readonly Field<RxItemPurchaseMenu, Actor> Customer = new Field<RxItemPurchaseMenu, Actor>("user");

        static readonly List<Threat> threats = new List<Threat>();
        static readonly HashSet<Actor> leaving = new HashSet<Actor>();
        static MonoBehaviour runner;
        static GameObject smoke;

        static bool IsHost
        {
            get { return LazySingletonBehavior<NetworkManager>.HasInstance && LazySingletonBehavior<NetworkManager>.Instance.IsSimulationServer; }
        }

        public static void Patch(Harmony harmony, MonoBehaviour plugin)
        {
            runner = plugin;
            Type me = typeof(OldMan);
            harmony.Patch(AccessTools.Method(typeof(WeaponBody), "OnEnter"), new HarmonyMethod(me, "WeaponTouch"));
            harmony.Patch(AccessTools.Method(typeof(Projectile), "Hit", new[] { typeof(Vector3), typeof(Quaternion), typeof(bool) }), new HarmonyMethod(me, "BombBurst"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "Receive"), new HarmonyMethod(me, "Receive"));
        }

        static bool IsOldMan(Actor a) { return a != null && a.Body != null && a.ActorDef != null && a.ActorDef.id == Id; }

        // ---- Нападение

        // Удар, стрела или луч посоха коснулись кого-то.
        public static void WeaponTouch(WeaponBody __instance, Collider other)
        {
            if (other == null || !Striking.Get(__instance) || !IsHost) return;
            Actor attacker = __instance.Wielder;
            if (attacker == null || !attacker.IsPlayer) return;
            Actor man = Actor.GetActor(other);
            if (IsOldMan(man)) Attacked(man, attacker);
        }

        // Бомба может упасть рядом и его самого не задеть.
        public static void BombBurst(Projectile __instance, Vector3 position)
        {
            if (__instance.ItemDef == null || __instance.ItemDef.id.IndexOf("bomb", StringComparison.OrdinalIgnoreCase) < 0 || !IsHost) return;
            Actor attacker = __instance.Wielder;
            if (attacker == null || !attacker.IsPlayer) return;
            Actor man = Nearest(position);
            if (man != null && Vector3.Distance(Middle(man), position) <= BombRadius + man.Radius) Attacked(man, attacker);
        }

        static Vector3 Middle(Actor a) { return a.Position + Vector3.up * a.Height * 0.4f; }

        static Actor Nearest(Vector3 position)
        {
            Actor best = null;
            foreach (Actor a in LazySingletonBehavior<ActorManager>.Instance.Actors)
                if (IsOldMan(a) && (best == null || (a.Position - position).sqrMagnitude < (best.Position - position).sqrMagnitude)) best = a;
            return best;
        }

        static void Attacked(Actor man, Actor attacker)
        {
            if (leaving.Contains(man)) return;
            Tell(man, attacker);
            runner.StartCoroutine(Leave(man, attacker));
        }

        // ---- Уход

        static IEnumerator Leave(Actor man, Actor attacker)
        {
            leaving.RemoveWhere(a => a == null);
            if (!leaving.Add(man)) yield break;
            Debug.Log("[NecroMerchant] old man attacked");
            Shop shop = man.GetComponentInParent<Shop>();
            GameObject all = shop == null ? man.Body.gameObject : shop.gameObject, body = man.Body.gameObject;
            CloseShop(all);
            LoadSmoke();
            AkSoundEngine.StopAll(body); // прервать обычное бормотание
            AkSoundEngine.SetGameObjectOutputBusVolume(body, Loudness);
            if (AkSoundEngine.PostEvent(Voice, body) == 0) Debug.Log("[NecroMerchant] no sound " + Voice);
            Threat threat = new Threat(man, attacker);
            threats.Add(threat);
            yield return new WaitForSeconds(ThreatTime);
            if (man != null && man.Body != null)
            {
                if (smoke != null) PoolManagerExtensions.Spawn(smoke, null, man.Body.transform.position, man.Body.transform.rotation);
                man.ApplyVanish(FadeTime, null);
                yield return new WaitForSeconds(FadeTime);
            }
            threats.Remove(threat);
            leaving.Remove(man);
            if (all == null) yield break; // сменился этаж
            CloseShop(all);
            all.SetActive(false);
            Debug.Log("[NecroMerchant] old man left");
        }

        static void CloseShop(GameObject all)
        {
            foreach (InteractableObject i in all.GetComponentsInChildren<InteractableObject>(true)) i.disabled = true;
            foreach (RxItemPurchaseMenu menu in all.GetComponentsInChildren<RxItemPurchaseMenu>(true))
            {
                Actor customer = Customer.Get(menu);
                if (Trading.Get(menu) && customer != null && customer.IsLocalPlayer && SceneSingletonBehavior<ItemMenuController>.HasInstance)
                    SceneSingletonBehavior<ItemMenuController>.Instance.Deactivate();
            }
        }

        static void LoadSmoke()
        {
            if (smoke != null) return;
            foreach (AssetManifest.Entry e in AssetManifest.Instance.Entries)
            {
                if (e.aref == null || !e.aref.EndsWith("/" + Thief)) continue;
                PrefabManager.LoadAsync<GameObject>(e.aref, delegate(GameObject bandit)
                {
                    ActorFXGroup fx = bandit == null ? null : bandit.GetComponentInChildren<ActorFXGroup>(true);
                    if (fx != null) smoke = Smoke.Get(fx);
                    if (smoke == null) Debug.Log("[NecroMerchant] no smoke");
                }, 0);
                return;
            }
        }

        // До анимации возвращаем кости на место, после неё ставим по-своему.
        public static void Update() { foreach (Threat t in threats) t.Restore(); }
        public static void LateUpdate() { foreach (Threat t in threats) t.Pose(); }

        // ---- Сеть. Сообщение идёт от имени обидчика.

        static void Tell(Actor man, Actor attacker)
        {
            NetworkManager net = LazySingletonBehavior<NetworkManager>.Instance;
            if (!net.IsMultiplayer) return;
            SerializationStream s = ObjectDataRouter.Singleton.GetRoutedBuffer(attacker, Serialization.STORAGE_SPACE_BYTE + Serialization.STORAGE_SPACE_VECTOR3);
            if (s == null) return;
            s.PutByte(Mark);
            s.PutVector3(man.Position);
            net.SendReliable(s);
        }

        public static bool Receive(Actor __instance, SerializationStream stream)
        {
            if (stream.bytes[stream.offset] != Mark) return true;
            stream.GetByte();
            Vector3 place = stream.GetVector3();
            Actor man = IsHost ? null : Nearest(place);
            if (man != null && Vector3.Distance(man.Position, place) < 3f) runner.StartCoroutine(Leave(man, __instance));
            return false;
        }
    }
}
