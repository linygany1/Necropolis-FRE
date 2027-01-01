using System;
using System.Collections.Generic;
using HarmonyLib;
using HBS;
using HBS.Net;
using HBS.Util;
using InControl;
using Necro;
using Necro.UI;
using NecroMods;
using UnityEngine;

namespace NecroGestures
{
    // Жесты героя: свистнуть, помахать, указать вперёд, сесть на землю. Показывает их игра каждого участника сама,
    // по сети идёт только «начал», «заканчивает» и «бросил».
    public static class Gestures
    {
        const byte Mark = 179;
        enum Step : byte { Start, Finish, Drop }

        // Сколько длится вход в позу, выход из неё и сам жест. 0: пока игрок не нажмёт что-нибудь.
        static readonly float[] In = { 0f, 0.22f, 0.3f, 0.35f, 0.95f }, Out = { 0f, 0.28f, 0.4f, 0.45f, 0.95f }, Length = { 0f, 1.25f, 2.3f, 0f, 0f };
        const float DropTime = 0.14f;       // если перебили ударом или уклонением
        const float WhistleAt = 0.28f;
        const float Remind = 2f, Forget = 7f; // напоминаем остальным, что герой всё ещё сидит: вдруг кто-то только вошёл

        class Show
        {
            public Kind Kind;
            public Pose Pose;
            public float Started, Ended = -1f, OutTime, Weight, Pitch, Heard, Told, Blade;
            public int Tune;
            public bool IsLocked, LeftBusy, HasWhistled, StickRested;
            public Quaternion From, To;
        }

        static readonly Dictionary<Actor, Show> shows = new Dictionary<Actor, Show>();
        static readonly List<Actor> over = new List<Actor>();
        static Kind next;

        static readonly Dictionary<string, Field<ThirdPersonCameraControl, InputControlType>> controls = new Dictionary<string, Field<ThirdPersonCameraControl, InputControlType>>();
        static readonly System.Reflection.MethodInfo Device = AccessTools.PropertyGetter(typeof(ThirdPersonCameraControl), "InputDevice");

        public static void Patch(Harmony harmony)
        {
            Type me = typeof(Gestures);
            foreach (string name in new[] { "cDodge", "cKeyDodge", "cRPrimary", "cRSecondary", "cLPrimary", "cLSecondary", "cJump", "cKeyJump", "cInteract", "cKeyInteract", "cUse", "cKeyUse", "cKeyLeft", "cKeyRight", "cKeyForward", "cKeyBackward" })
                controls[name] = new Field<ThirdPersonCameraControl, InputControlType>(name);
            harmony.Patch(AccessTools.Method(typeof(ThirdPersonCameraControl), "UpdateInput"), new HarmonyMethod(me, "Input"));
            harmony.Patch(AccessTools.Method(typeof(ThirdPersonCameraControl), "CheckForInventoryInput"), new HarmonyMethod(me, "Digits"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "Receive"), new HarmonyMethod(me, "Receive"));
        }

        static Actor Hero { get { return ThirdPersonCameraControl.HasInstance ? ThirdPersonCameraControl.Instance.CharacterActor : null; } }

        static bool IsBusyScreen
        {
            get
            {
                return DeathScreen.IsScreenActive || Menu_MainMenu.IsShowing || ModalDialogController.IsShowing
                    || LazySingletonBehavior<UIManager>.HasInstance && LazySingletonBehavior<UIManager>.Instance.IsMenusActive;
            }
        }

        static bool CanStart(Actor hero)
        {
            return hero.IsAlive && hero.Body != null && !hero.IsInAir && !hero.IsAttacking && !hero.IsDodging && !hero.IsInteracting && !hero.IsStagger && !hero.IsKnockdown;
        }

        // ---- Кнопки

        // Пока открыта панель, цифры выбирают жест, а не оружие.
        public static bool Digits() { return !Panel.IsOpen; }

        // false: этот кадр игра кнопок не увидит.
        public static bool Input(ThirdPersonCameraControl __instance, ref bool __result)
        {
            Actor hero = __instance.CharacterActor;
            Show show;
            if (hero == null || !shows.TryGetValue(hero, out show) || IsBusyScreen) return true;
            InputDevice device = (InputDevice)Device.Invoke(__instance, null);
            if (device == null) return true;
            NecroKeyboardManager mouse = SceneSingletonBehavior<NecroKeyboardManager>.Instance;
            if (Any(__instance, device, "cDodge", "cKeyDodge", "cRPrimary", "cRSecondary", "cLPrimary", "cLSecondary")
                || mouse != null && (device.GetControl(mouse.cKeyLPrimary).WasPressed || device.GetControl(mouse.cKeyLSecondary).WasPressed
                    || device.GetControl(mouse.cKeyRPrimary).WasPressed || device.GetControl(mouse.cKeyRSecondary).WasPressed))
            {
                next = Kind.None;
                Drop(hero, show, true);
                return true;
            }
            if (!show.IsLocked) return true;
            bool acts = Any(__instance, device, "cJump", "cKeyJump", "cInteract", "cKeyInteract", "cUse", "cKeyUse");
            float stick = device.LeftStick.Vector.magnitude;
            if (stick < 0.2f) show.StickRested = true;
            bool walks = Any(__instance, device, "cKeyLeft", "cKeyRight", "cKeyForward", "cKeyBackward") || show.StickRested && stick > 0.5f;
            if (acts || walks) { next = Kind.None; Finish(hero, show, true); }
            if (!acts) return true;
            __result = true;
            return false;
        }

        static bool Any(ThirdPersonCameraControl control, InputDevice device, params string[] names)
        {
            foreach (string name in names) if (device.GetControl(controls[name].Get(control)).WasPressed) return true;
            return false;
        }

        static void Keys()
        {
            Actor hero = Hero;
            if (hero == null || IsBusyScreen || !hero.IsAlive) { Panel.Close(); return; }
            if (UnityEngine.Input.GetKeyDown(Panel.Key)) Panel.Toggle();
            int choice = Panel.Choice();
            if (choice == 0) return;
            Panel.Close();
            Begin(hero, (Kind)choice);
        }

        // ---- Ход жеста

        public static void Begin(Actor hero, Kind kind)
        {
            Show show;
            if (shows.TryGetValue(hero, out show)) { next = kind; Finish(hero, show, true); return; } // сначала закончит прежний
            if (!CanStart(hero)) return;
            show = Add(hero, kind, UnityEngine.Random.Range(0, Whistle.Count), 0f);
            if (show == null) return;
            if (kind == Kind.Point || kind == Kind.Sit)
            {
                hero.SetMoveForward(0f, true); // иначе герой, который шёл, едет дальше
                hero.SetMoveStrafe(0f, true);
                hero._OnSetAnimLock(1);
                show.IsLocked = true;
            }
            if (kind == Kind.Point)
            {
                Vector3 look = ThirdPersonCameraControl.Instance.transform.forward;
                show.Pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg, -55f, 35f);
                look.y = 0f;
                if (look.sqrMagnitude > 0.001f) show.To = Quaternion.LookRotation(look);
            }
            Tell(hero, show, Step.Start);
        }

        static Show Add(Actor hero, Kind kind, int tune, float age)
        {
            Pose pose = new Pose(hero);
            if (!pose.IsReady) { Debug.LogWarning("[NecroGestures] unknown skeleton " + hero.name); return null; }
            Inventory inventory = Inventory.Get(hero.gameObject, true);
            Show show = new Show { Kind = kind, Pose = pose, Tune = tune, Started = Time.time - age, Heard = Time.time, Told = Time.time, From = hero.Rotation, To = hero.Rotation };
            show.HasWhistled = kind != Kind.Whistle || age > 1f;
            show.LeftBusy = inventory != null && inventory.GetActiveEquippedFromBone("j_l_weapon", true) != null;
            show.Blade = Blade(inventory == null ? null : inventory.GetActiveEquippedFromBone("j_r_weapon", true) as WeaponBody);
            shows[hero] = show;
            return show;
        }

        // На сколько оружие выступает вперёд из ладони. У кастетов и перчаток почти ни на сколько.
        static float Blade(WeaponBody weapon)
        {
            if (weapon == null) return 0f;
            float longest = 0f;
            foreach (MeshFilter f in weapon.GetComponentsInChildren<MeshFilter>())
                if (f.sharedMesh != null && f.name.StartsWith("sm")) longest = Mathf.Max(longest, Vector3.Scale(f.sharedMesh.bounds.size, f.transform.lossyScale).magnitude);
            return longest;
        }

        static void Finish(Actor hero, Show show, bool tell)
        {
            if (show.Ended >= 0f) return;
            show.Ended = Time.time;
            show.OutTime = Out[(int)show.Kind];
            if (tell) Tell(hero, show, Step.Finish);
        }

        // Бросить сразу: герой свободен, а тело за мгновение возвращается к обычной анимации.
        static void Drop(Actor hero, Show show, bool tell)
        {
            if (show.Ended >= 0f && show.OutTime == DropTime) return;
            Unlock(hero, show);
            show.Ended = Time.time;
            show.OutTime = DropTime;
            if (tell) Tell(hero, show, Step.Drop);
        }

        static void Unlock(Actor hero, Show show)
        {
            if (!show.IsLocked) return;
            show.IsLocked = false;
            if (hero != null && hero.IsAlive && !hero.IsStagger && !hero.IsKnockdown) hero._OnClearAnimLock(); // если сбили, дальше управляет сама игра
        }

        public static void Update()
        {
            foreach (Show show in shows.Values) show.Pose.Restore();
            Keys();
            Actor mine = Hero;
            foreach (KeyValuePair<Actor, Show> pair in shows)
            {
                Actor hero = pair.Key;
                Show show = pair.Value;
                if (hero == null || hero.Body == null) { over.Add(hero); continue; }
                bool isMine = hero == mine;
                float age = Time.time - show.Started;
                if (!hero.IsAlive || hero.IsStagger || hero.IsKnockdown) { if (isMine) next = Kind.None; Drop(hero, show, isMine); }
                if (show.Ended < 0f)
                {
                    float length = Length[(int)show.Kind];
                    if (length > 0f && age > length) Finish(hero, show, false);
                    else if (isMine && length == 0f && Time.time - show.Told > Remind) { show.Told = Time.time; Tell(hero, show, Step.Start); }
                    else if (!isMine && length == 0f && Time.time - show.Heard > Forget) Finish(hero, show, false);
                }
                if (!show.HasWhistled && age > WhistleAt) { show.HasWhistled = true; if (show.OutTime != DropTime) Whistle.Play(hero, show.Tune); }
                if (show.IsLocked && show.Kind == Kind.Point && age < 0.35f) hero.Rotation = Quaternion.Slerp(show.From, show.To, Mathf.SmoothStep(0f, 1f, age / 0.25f));
                if (show.Ended >= 0f && Time.time - show.Ended >= show.OutTime) { Unlock(hero, show); over.Add(hero); }
            }
            foreach (Actor hero in over) shows.Remove(hero);
            over.Clear();
            if (next == Kind.None || mine == null || shows.ContainsKey(mine)) return;
            Kind kind = next;
            next = Kind.None;
            Begin(mine, kind);
        }

        public static void LateUpdate()
        {
            foreach (KeyValuePair<Actor, Show> pair in shows)
            {
                Show show = pair.Value;
                if (pair.Key == null || pair.Key.Body == null) continue;
                float age = Time.time - show.Started;
                if (show.Ended < 0f) show.Weight = Mathf.Clamp01(age / In[(int)show.Kind]);
                else show.Weight = Mathf.MoveTowards(show.Weight, 0f, Time.deltaTime / Mathf.Max(0.01f, show.OutTime));
                show.Pose.Apply(show.Kind, Mathf.SmoothStep(0f, 1f, show.Weight), age, show.Pitch, show.LeftBusy, show.Blade);
            }
        }

        // ---- Сеть

        static void Tell(Actor hero, Show show, Step step)
        {
            if (!LazySingletonBehavior<NetworkManager>.HasInstance) return;
            NetworkManager net = LazySingletonBehavior<NetworkManager>.Instance;
            if (!net.IsMultiplayer) return;
            SerializationStream s = ObjectDataRouter.Singleton.GetRoutedBuffer(hero, Serialization.STORAGE_SPACE_BYTE * 4 + Serialization.STORAGE_SPACE_VECTOR3);
            if (s == null) return;
            s.PutByte(Mark);
            s.PutByte((byte)step);
            s.PutByte((byte)show.Kind);
            s.PutByte((byte)show.Tune);
            s.PutVector3(new Vector3(Time.time - show.Started, show.Pitch, 0f));
            net.SendReliable(s);
        }

        public static bool Receive(Actor __instance, SerializationStream stream, bool __runOriginal)
        {
            if (!__runOriginal) return false; // сообщение уже разобрал другой мод
            if (!Game.IsOurs(stream, Mark)) return true;
            Step step = (Step)stream.GetByte();
            Kind kind = (Kind)stream.GetByte();
            int tune = stream.GetByte();
            Vector3 numbers = stream.GetVector3();
            if (__instance.IsLocalPlayer || __instance.Body == null || kind < Kind.Whistle || kind > Kind.Sit) return false;
            Show show;
            shows.TryGetValue(__instance, out show);
            if (step == Step.Start)
            {
                if (show != null && show.Kind == kind && show.Ended < 0f) { show.Heard = Time.time; return false; }
                if (show != null) show.Pose.Restore();
                show = Add(__instance, kind, tune, numbers.x);
                if (show != null) show.Pitch = numbers.y;
            }
            else if (show != null && step == Step.Finish) Finish(__instance, show, false);
            else if (show != null) Drop(__instance, show, false);
            return false;
        }
    }
}
