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
    // Через пять минут он возвращается в таком же дыму, если рядом есть игрок. Комнату, из которой все ушли, игра выгружает
    // и потом загружает заново вместе с ним, поэтому мод помнит, откуда он ушёл, и до срока снова его прячет.
    public static class OldMan
    {
        const string Id = "OldManNormal";
        const string Voice = "dorman_play_StartVO"; // его собственный голос
        const string Thief = "ab-bandit-base";  // отсюда берём дым
        const float BombRadius = 2.5f;          // бомба, взорвавшаяся не дальше этого, тоже нападение
        const float Loudness = 1.8f;
        const float ThreatTime = 2.6f, FadeTime = 1f; // Бандит растворяется столько же
        const float AwayTime = 300f;            // столько его нет
        const float Company = 25f;              // вернётся, если игрок не дальше этого
        const float SamePlace = 6f;             // лавки ближе этого друг к другу не бывает
        const byte Mark = 178;

        static readonly Field<WeaponBody, bool> Striking = new Field<WeaponBody, bool>("striking");
        static readonly Field<ActorFXGroup, GameObject> Smoke = new Field<ActorFXGroup, GameObject>("fleeVanishFXPrefab");
        static readonly Field<RxItemPurchaseMenu, bool> Trading = new Field<RxItemPurchaseMenu, bool>("inUse");
        static readonly Field<RxItemPurchaseMenu, Actor> Customer = new Field<RxItemPurchaseMenu, Actor>("user");

        static readonly Field<Shop, Actor> Keeper = new Field<Shop, Actor>("thisActor");
        static readonly System.Reflection.MethodInfo Blend = AccessTools.Method(typeof(Actor), "RendererKeywordBlend");
        static readonly System.Reflection.MethodInfo Mumble = AccessTools.Method(typeof(NecroAudioEvent), "Start");
        static readonly Field<NecroAudioEvent, Coroutine> Mumbling = new Field<NecroAudioEvent, Coroutine>("activeEventRoutine");

        class Absence
        {
            public Vector3 Place;
            public float Back;          // когда вернётся
            public int Run;             // в каком забеге это было
            public GameObject All;      // спрятанная лавка или null, если её комната выгружена
        }

        static readonly List<Absence> absences = new List<Absence>();
        static float nextCheck;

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
            harmony.Patch(AccessTools.Method(typeof(Shop), "Start"), null, new HarmonyMethod(me, "ShopLoaded"));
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
            Remember(man.Position);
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
            Absence absence = Find(all.transform.position);
            if (absence != null) absence.All = all;
            Hide(all);
            Debug.Log("[NecroMerchant] old man left");
        }

        // Голос у него длинный и сам не умолкает, даже когда его самого уже не видно.
        static void Hide(GameObject all)
        {
            CloseShop(all);
            foreach (AkGameObj voice in all.GetComponentsInChildren<AkGameObj>(true)) AkSoundEngine.StopAll(voice.gameObject);
            all.SetActive(false);
        }

        // ---- Возвращение. Каждый участник отсчитывает время сам, с одного и того же сообщения.

        static int Run { get { return NecropoloidSingleton.CurrentNecropoloidSeed; } }

        static void Remember(Vector3 place)
        {
            absences.RemoveAll(a => a.Run != Run || Vector3.Distance(a.Place, place) < SamePlace);
            absences.Add(new Absence { Place = place, Run = Run, Back = Time.time + AwayTime });
        }

        static Absence Find(Vector3 place) { return absences.Find(a => a.Run == Run && Vector3.Distance(a.Place, place) < SamePlace); }

        public static void ShopLoaded(Shop __instance)
        {
            if (absences.Count > 0 && Find(__instance.transform.position) != null) runner.StartCoroutine(HideLoaded(__instance));
        }

        static IEnumerator HideLoaded(Shop shop)
        {
            GameObject all = shop.gameObject;
            Actor man = null;
            for (float end = Time.time + 10f; Time.time < end; )
            {
                if (all == null) yield break;
                man = Keeper.Get(shop);
                if (man != null && man.Body != null) break;
                yield return null;
            }
            if (!IsOldMan(man)) yield break;
            yield return null; // дать игре закончить с ним
            if (all == null) yield break;
            Absence absence = Find(all.transform.position);
            if (absence == null || absence.All != null) yield break;
            absence.All = all;
            Hide(all);
            Debug.Log("[NecroMerchant] old man is still away");
        }

        static void Check()
        {
            if (absences.Count == 0 || Time.time < nextCheck) return;
            nextCheck = Time.time + 0.5f;
            for (int i = absences.Count - 1; i >= 0; i--)
            {
                Absence a = absences[i];
                if (a.Run != Run) { absences.RemoveAt(i); continue; }
                if (a.All == null || Time.time < a.Back || !HasCompany(a.Place)) continue;
                absences.RemoveAt(i);
                runner.StartCoroutine(Return(a.All));
            }
        }

        static bool HasCompany(Vector3 place)
        {
            foreach (Actor a in LazySingletonBehavior<ActorManager>.Instance.Actors)
                if (a != null && a.IsPlayer && a.IsAlive && a.Body != null && Vector3.Distance(a.Position, place) < Company) return true;
            return false;
        }

        static IEnumerator Return(GameObject all)
        {
            LoadSmoke();
            for (float end = Time.time + 3f; smoke == null && Time.time < end; ) yield return null;
            if (all == null) yield break;
            all.SetActive(true);
            Actor man = Keeper.Get(all.GetComponentInChildren<Shop>(true));
            if (man == null || man.Body == null) yield break;
            leaving.Add(man); // пока не появился, не обижается
            Transform body = man.Body.transform;
            if (smoke != null) PoolManagerExtensions.Spawn(smoke, null, body.position, body.rotation);
            man.ApplyVanish(0f, null);
            Blend.Invoke(man, new object[] { false, "_TELEPORT", "_TeleportFade", FadeTime, null });
            AkSoundEngine.SetGameObjectOutputBusVolume(body.gameObject, 1f);
            foreach (NecroAudioEvent voice in all.GetComponentsInChildren<NecroAudioEvent>(true))
            {
                Mumbling.Set(voice, null);
                Mumble.Invoke(voice, null);
            }
            Debug.Log("[NecroMerchant] old man is back");
            yield return new WaitForSeconds(FadeTime);
            leaving.Remove(man);
            if (all == null) yield break;
            foreach (InteractableObject i in all.GetComponentsInChildren<InteractableObject>(true)) i.disabled = false;
        }

        // Для окна проверки: пять минут прошли. Отвечает, скольких Стариков это касается.
        public static int Hurry()
        {
            foreach (Absence a in absences) a.Back = 0f;
            return absences.Count;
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
        public static void Update()
        {
            foreach (Threat t in threats) t.Restore();
            Check();
        }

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

        public static bool Receive(Actor __instance, SerializationStream stream, bool __runOriginal)
        {
            if (!__runOriginal) return false; // сообщение уже разобрал другой мод
            if (!Game.IsOurs(stream, Mark)) return true;
            Vector3 place = stream.GetVector3();
            if (IsHost) return false;
            Remember(place); // его комната здесь может быть и не загружена
            Actor man = Nearest(place);
            if (man != null && Vector3.Distance(man.Position, place) < 3f) runner.StartCoroutine(Leave(man, __instance));
            return false;
        }
    }
}
