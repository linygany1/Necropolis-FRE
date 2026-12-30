using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using HBS;
using HBS.Nav;
using HBS.Signaling;
using Necro;
using Necro.Signaling;
using NecroMods;
using UnityEngine;

namespace NecroWorld
{
    // Обычные двери закрываются сами через пять минут после открытия, и их можно открыть снова.
    // Двери за гемы и двери безопасных комнат остаются как есть.
    public static class Doors
    {
        public static float OpenSeconds = 300f;
        const float Clearance = 1.5f; // ближе к проёму никого быть не должно
        // Звук двери начинается с трёх секунд тишины: при открытии их занимает движение героя.
        // Поэтому при закрытии звук запускается раньше створок и створки трогаются через секунду после первого удара, как при открытии.
        const float SoundLead = 2.3f;

        class Door
        {
            public SaveInteractableChooser Chooser;
            public InteractableObject Handle;
            public List<Behaviour> Behaviours = new List<Behaviour>(); // что было включено до открытия
            public List<Collider> Colliders = new List<Collider>();
            public float CloseAt;
            public Coroutine Closing;
        }

        static readonly Field<SaveInteractableChooser, GameObject> InitialRoot = new Field<SaveInteractableChooser, GameObject>("initialRoot");
        static readonly Field<SaveInteractableChooser, GameObject> UsedRoot = new Field<SaveInteractableChooser, GameObject>("usedRoot");
        static readonly Field<SaveInteractableChooser, InteractableObject> Initial = new Field<SaveInteractableChooser, InteractableObject>("initialInteractable");
        static readonly Field<InteractableObject, bool> Used = new Field<InteractableObject, bool>("used");
        static readonly Field<InteractableObject, Actor> UsedBy = new Field<InteractableObject, Actor>("usedBy");
        static readonly Field<InteractableObject, bool> Handled = new Field<InteractableObject, bool>("useOnceAndHandled");
        static readonly Field<InteractableObject, HashSet<Actor>> Pending = new Field<InteractableObject, HashSet<Actor>>("pendingInteractions");
        static readonly Field<RxAnimation, Animation> Target = new Field<RxAnimation, Animation>("targetAnimation");
        static readonly Field<RxAnimation, AnimationClip> OpenClip = new Field<RxAnimation, AnimationClip>("activationClip");

        static readonly List<Door> doors = new List<Door>();
        static MonoBehaviour host;

        public static void Patch(Harmony harmony, MonoBehaviour plugin)
        {
            host = plugin;
            harmony.Patch(AccessTools.Method(typeof(InteractableObject), "HandleInteract"),
                new HarmonyMethod(typeof(Doors), "BeforeOpen"), new HarmonyMethod(typeof(Doors), "AfterOpen"));
            harmony.Patch(AccessTools.Method(typeof(SaveInteractableChooser), "Load"), null, new HarmonyMethod(typeof(Doors), "AfterLoad"));
        }

        // Обычная дверь: без платы и не в безопасной комнате.
        public static bool IsOrdinary(SaveInteractableChooser chooser)
        {
            if (chooser == null) return false;
            GameObject root = InitialRoot.Get(chooser);
            if (root == null || UsedRoot.Get(chooser) == null || root.name != "door_unlocked") return false;
            for (Transform t = chooser.transform; t != null; t = t.parent)
                if (t.name.IndexOf("elevator", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            if (!LazySingletonBehavior<NecropoloidSingleton>.HasInstance) return true;
            Necropoloid.Cell cell = GameDirector.GetNecroCellForPoint(chooser.transform.position);
            return cell == null || cell.moduleName == null || cell.moduleName.IndexOf("elevator", StringComparison.OrdinalIgnoreCase) < 0;
        }

        static Door Find(SaveInteractableChooser chooser)
        {
            foreach (Door d in doors) if (d.Chooser == chooser) return d;
            return null;
        }

        public static void BeforeOpen(InteractableObject __instance, ref object __state)
        {
            if (Handled.Get(__instance)) return;
            SaveInteractableChooser chooser = __instance.GetComponentInParent<SaveInteractableChooser>();
            if (!IsOrdinary(chooser) || !__instance.transform.IsChildOf(InitialRoot.Get(chooser).transform)) return;
            Door d = new Door();
            d.Chooser = chooser;
            d.Handle = __instance;
            foreach (Behaviour b in InitialRoot.Get(chooser).GetComponentsInChildren<Behaviour>(true)) if (b.enabled) d.Behaviours.Add(b);
            foreach (Collider c in InitialRoot.Get(chooser).GetComponentsInChildren<Collider>(true)) if (c.enabled) d.Colliders.Add(c);
            __state = d;
        }

        public static void AfterOpen(InteractableObject __instance, object __state)
        {
            Door d = __state as Door;
            if (d != null && Handled.Get(__instance)) Watch(d);
        }

        // Комната загрузилась из сохранения, и дверь в ней уже открыта.
        public static void AfterLoad(SaveInteractableChooser __instance)
        {
            if (!IsOrdinary(__instance) || !UsedRoot.Get(__instance).activeSelf) return;
            Door d = new Door();
            d.Chooser = __instance;
            d.Handle = InitialRoot.Get(__instance).GetComponentInChildren<InteractableObject>(true);
            if (d.Handle != null) Watch(d);
        }

        static void Watch(Door d)
        {
            Door old = Find(d.Chooser);
            if (old != null) doors.Remove(old);
            d.CloseAt = Time.time + OpenSeconds;
            doors.Add(d);
            Debug.Log("[NecroWorld] door opened at " + d.Chooser.transform.position);
        }

        public static void Update()
        {
            for (int i = doors.Count - 1; i >= 0; i--)
            {
                Door d = doors[i];
                if (d.Chooser == null || d.Handle == null) { doors.RemoveAt(i); continue; } // комнату выгрузили
                if (Time.time < d.CloseAt || d.Closing != null || !d.Chooser.gameObject.activeInHierarchy) continue;
                if (IsBlocked(d)) { d.CloseAt = Time.time + 1f; continue; }
                d.Closing = host.StartCoroutine(Close(d));
            }
        }

        // Для окна проверки: сколько дверей ждут закрытия и закрыть их не дожидаясь.
        public static int Waiting { get { return doors.FindAll(d => d.Chooser != null && d.Closing == null).Count; } }
        public static void CloseNow() { foreach (Door d in doors) d.CloseAt = Time.time; }

        static Bounds Doorway(Door d)
        {
            Bounds? b = null;
            foreach (NavInvalidator n in InitialRoot.Get(d.Chooser).GetComponentsInChildren<NavInvalidator>(true))
                foreach (BoxCollider c in n.GetComponents<BoxCollider>())
                    for (int i = 0; i < 8; i++) // у выключенного коллайдера границы пустые, считаем сами
                    {
                        Vector3 corner = c.center + Vector3.Scale(c.size, new Vector3((i & 1) - 0.5f, (i >> 1 & 1) - 0.5f, (i >> 2 & 1) - 0.5f));
                        Vector3 p = c.transform.TransformPoint(corner);
                        if (b == null) b = new Bounds(p, Vector3.zero);
                        else { Bounds g = b.Value; g.Encapsulate(p); b = g; }
                    }
            return b ?? new Bounds(d.Chooser.transform.position + Vector3.up * 2f, new Vector3(6f, 6f, 6f));
        }

        static bool IsBlocked(Door d)
        {
            Bounds b = Doorway(d);
            b.Expand(Clearance * 2f);
            foreach (Actor actor in LazySingletonBehavior<ActorManager>.Instance.Actors)
                if (actor != null && actor.IsAlive && b.Contains(actor.Position + Vector3.up)) return true;
            return false;
        }

        static IEnumerator Close(Door d)
        {
            GameObject root = InitialRoot.Get(d.Chooser), open = UsedRoot.Get(d.Chooser);
            AudioEventsAsset sound = d.Handle.onInteractAudio;
            if (sound != null)
            {
                // У двери из сохранения ручка ещё выключена, звук идёт от самой двери.
                GameObject source = d.Handle.gameObject.activeInHierarchy ? d.Handle.gameObject : d.Chooser.gameObject;
                sound.PostEvent(source);
                float start = Time.time + SoundLead;
                while (Time.time < start) yield return null;
                if (d.Chooser == null || d.Handle == null) yield break;
                if (!d.Chooser.gameObject.activeInHierarchy || IsBlocked(d))
                {
                    // В проём успели войти: звук отменяется, пока он ещё не слышен.
                    AkSoundEngine.ExecuteActionOnEvent(unchecked((uint)sound.id), AkActionOnEventType.AkActionOnEventType_Stop, source);
                    d.CloseAt = Time.time + 1f;
                    d.Closing = null;
                    yield break;
                }
            }
            // Пока створки едут, дверь занята: нажатие в этот момент пропало бы.
            Used.Set(d.Handle, true);
            Handled.Set(d.Handle, true);
            if (open.activeSelf) { open.SetActive(false); root.SetActive(true); yield return null; }

            // Проход закрыт сразу, створки доезжают следом.
            foreach (Collider c in d.Colliders)
                if (c != null && !c.transform.IsChildOf(d.Handle.transform)) c.enabled = true;
            if (LazySingletonBehavior<NavManager>.HasInstance) LazySingletonBehavior<NavManager>.Instance.DirtyRegion(Doorway(d));
            foreach (RxMatFader f in root.GetComponentsInChildren<RxMatFader>()) f.Activate(false);

            float wait = 0f;
            RxAnimation[] leaves = root.GetComponentsInChildren<RxAnimation>();
            foreach (RxAnimation leaf in leaves)
            {
                AnimationState s = State(leaf);
                if (s == null) continue;
                Target.Get(leaf).Stop();
                s.speed = -1f;
                s.time = s.length;
                Target.Get(leaf).Play(s.name);
                s.time = s.length;
                wait = Mathf.Max(wait, s.length);
            }
            float until = Time.time + wait;
            while (Time.time < until) yield return null;
            if (d.Chooser == null || d.Handle == null) yield break;

            foreach (RxAnimation leaf in leaves)
            {
                AnimationState s = leaf == null ? null : State(leaf);
                if (s == null) continue;
                s.enabled = true;
                s.weight = 1f;
                s.time = 0f;
                Target.Get(leaf).Sample();
                s.speed = 1f;
                Target.Get(leaf).Stop();
            }
            foreach (AnalogReceiver r in root.GetComponentsInChildren<AnalogReceiver>(true)) r.hasActivated = false;
            foreach (Behaviour b in d.Behaviours) if (b != null) b.enabled = true;
            foreach (Collider c in d.Colliders) if (c != null) c.enabled = true;

            Used.Set(d.Handle, false);
            Handled.Set(d.Handle, false);
            UsedBy.Set(d.Handle, null);
            Pending.Get(d.Handle).Clear();
            Initial.Set(d.Chooser, d.Handle); // сохранению и новым игрокам дверь снова отдаётся закрытой
            doors.Remove(d);
            Debug.Log("[NecroWorld] door closed at " + d.Chooser.transform.position);
        }

        static AnimationState State(RxAnimation leaf)
        {
            Animation target = Target.Get(leaf);
            AnimationClip clip = OpenClip.Get(leaf);
            return target == null || clip == null ? null : target[clip.name];
        }
    }
}
