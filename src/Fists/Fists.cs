using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HBS;
using Necro;
using NecroMods;
using UnityEngine;

namespace NecroFists
{
    // Бой голыми руками. Оружия в руке нет, в инвентаре и в сохранении тоже пусто, но удару в игре обязательно
    // нужен предмет. Поэтому к руке героя прикрепляется невидимый кинжал, а для толчка невидимый щит.
    // Толкать пустой левой рукой можно и с оружием в правой.
    // Игра узнаёт о них только в момент удара.
    public static class Fists
    {
        const string RightHand = "j_r_weapon", LeftHand = "j_l_weapon";
        const string FistItem = "BaseShortsword", ShoveItem = "SmallShield";
        const float FistDamage = 0.5f;  // доля от урона самого слабого кинжала
        const float ShoveCooldown = 2f;
        const float StepScale = 0.3f;   // рывок вперёд при ударе кулаком: в игре он рассчитан на меч
        const float BladeScale = 0.7f;  // длина удара от руки, доля от клинка кинжала
        const float Delay = 0.4f;       // при смене оружия рука пустеет на мгновение, это не считается

        // Невидимый предмет в руке.
        class Hidden
        {
            public WeaponBody Weapon;
            public string MoveSet;
            ActorBody body;
            bool dropped;

            public Hidden(Actor actor, string id)
            {
                body = actor.Body;
                ItemDef source = NecroMods.Game.Data.Items.Get(id);
                ItemDef def = (ItemDef)AccessTools.Method(typeof(object), "MemberwiseClone").Invoke(source, null);
                MoveSet = def.moveSet;
                Item item = new Item(def);
                item.SpawnPrefab(false, null, Vector3.zero, Quaternion.identity, delegate(GameObject shared)
                {
                    // Предметы игра использует повторно, поэтому прячем свою копию, а не её экземпляр.
                    GameObject own = shared == null ? null : UnityEngine.Object.Instantiate(shared);
                    item.DespawnPrefab();
                    if (own == null) return;
                    if (dropped || actor == null || actor.Body != body) { UnityEngine.Object.Destroy(own); return; }
                    Attach(actor, item, def, own);
                });
            }

            void Attach(Actor actor, Item item, ItemDef def, GameObject own)
            {
                Transform bone = actor.GetNamedTransform(def.boneRef);
                WeaponBody weapon = own.GetComponent<WeaponBody>();
                if (bone == null || weapon == null) { UnityEngine.Object.Destroy(own); return; }
                if (def.id == FistItem) Shorten(weapon);
                own.name = "NecroFists " + def.id;
                own.transform.SetParent(bone, false);
                own.transform.localPosition = Vector3.zero;
                own.transform.localRotation = Quaternion.identity;
                own.transform.localScale = Vector3.one;
                own.SetActive(true);
                weapon.Initialize();
                foreach (Renderer r in own.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                foreach (Light l in own.GetComponentsInChildren<Light>(true)) l.enabled = false;
                Renderers.Set(weapon, new Renderer[0]);
                Trail.Set(weapon, null);
                item.GameObject = own;
                weapon.Item = item;
                weapon.OnEquip();
                Weapon = weapon;
            }

            // Удар считается по длине клинка. Оставляем только часть у самой руки.
            static void Shorten(WeaponBody weapon)
            {
                foreach (Collider c in weapon.GetComponentsInChildren<Collider>(true))
                {
                    BoxCollider box = c as BoxCollider;
                    if (box == null) continue;
                    Vector3 size = box.size, center = box.center;
                    int axis = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
                    center[axis] -= Mathf.Sign(center[axis]) * size[axis] * (1f - BladeScale) / 2f;
                    size[axis] *= BladeScale;
                    box.center = center;
                    box.size = size;
                }
            }

            // Героя переодели в другое тело, или предмет уничтожен вместе со старым.
            public bool Fits(Actor actor) { return actor.Body == body && (ReferenceEquals(Weapon, null) || Weapon != null); }

            public void Drop()
            {
                dropped = true;
                if (Weapon == null) return;
                Weapon.OnUnequip();
                UnityEngine.Object.Destroy(Weapon.gameObject);
                Weapon = null;
            }
        }

        class Hands
        {
            public Inventory Inv;
            public Hidden Fist, Shove;
            public float RightFree, LeftFree, ShoveReady;
        }

        static readonly Field<Equippable, Renderer[]> Renderers = new Field<Equippable, Renderer[]>("renderers");
        static readonly Field<WeaponBody, Necro.FX.WeaponFXGroup> Trail = new Field<WeaponBody, Necro.FX.WeaponFXGroup>("fxGroup");
        static readonly Field<HBS.Nav.NavAgent, Vector3> Step = new Field<HBS.Nav.NavAgent, Vector3>("rootMotionPositionDelta");
        static readonly Field<Actor, ActionDef> Current = new Field<Actor, ActionDef>("currentAction");
        static readonly Field<Inventory, Dictionary<string, List<Equippable>>> Equipped = new Field<Inventory, Dictionary<string, List<Equippable>>>("equippedObjects");

        static readonly MethodInfo Stagger = AccessTools.Method(typeof(Actor), "NotifyWeaponStagger"), WeaponAudio = AccessTools.Method(typeof(Actor), "SelectWeaponAudio");

        static readonly Dictionary<Actor, Hands> heroes = new Dictionary<Actor, Hands>();
        static readonly List<Actor> gone = new List<Actor>();
        static bool inInput; // игра сейчас разбирает нажатия кнопок
        static bool soft;    // сейчас бьёт кулак: сбить с ног он не может

        static Hands Of(Actor actor)
        {
            Hands h;
            return !ReferenceEquals(actor, null) && heroes.TryGetValue(actor, out h) ? h : null;
        }

        static Hands Of(Inventory inv)
        {
            foreach (Hands h in heroes.Values) if (ReferenceEquals(h.Inv, inv)) return h;
            return null;
        }

        static WeaponBody Fist(Hands h) { return h == null || h.Fist == null ? null : h.Fist.Weapon; }
        static WeaponBody Shove(Hands h) { return h == null || h.Shove == null ? null : h.Shove.Weapon; }
        static bool IsFist(Hands h, ActionDef a) { return Fist(h) != null && a != null && a.ContainsMoveSet(h.Fist.MoveSet); }
        static bool IsShove(Hands h, ActionDef a) { return Shove(h) != null && a != null && a.ContainsMoveSet(h.Shove.MoveSet); }

        static bool IsEmpty(Inventory inv, string hand)
        {
            List<Equippable> list;
            return !Equipped.Get(inv).TryGetValue(hand, out list) || list == null || list.Count == 0;
        }

        // Для каждого героя, своего и чужого: чужих ударов без предмета в руке у нас тоже не было бы.
        public static void Update()
        {
            if (!LazySingletonBehavior<ActorManager>.HasInstance) return;
            foreach (Actor actor in LazySingletonBehavior<ActorManager>.Instance.Actors)
            {
                if (actor == null || !actor.IsPlayer || !actor.IsAlive || actor.Body == null) continue;
                Inventory inv = Inventory.Get(actor.gameObject, true);
                if (inv == null) continue;
                Hands h = Of(actor);
                if (h == null) heroes[actor] = h = new Hands();
                h.Inv = inv;
                bool busy = inv.HasPendingEquipment;
                h.RightFree = !busy && IsEmpty(inv, RightHand) ? h.RightFree + Time.deltaTime : 0f;
                h.LeftFree = !busy && IsEmpty(inv, LeftHand) ? h.LeftFree + Time.deltaTime : 0f;
                Hold(actor, ref h.Fist, h.RightFree > Delay, FistItem);
                Hold(actor, ref h.Shove, h.LeftFree > Delay, ShoveItem);
            }
            foreach (KeyValuePair<Actor, Hands> p in heroes)
                if (p.Key == null || !p.Key.gameObject.activeInHierarchy) gone.Add(p.Key);
            foreach (Actor actor in gone)
            {
                Hands h = heroes[actor];
                heroes.Remove(actor);
                if (h.Fist != null) h.Fist.Drop();
                if (h.Shove != null) h.Shove.Drop();
            }
            gone.Clear();
        }

        static void Hold(Actor actor, ref Hidden item, bool free, string id)
        {
            if (item != null && (!free || !item.Fits(actor))) { item.Drop(); item = null; }
            if (item == null && free)
            {
                item = new Hidden(actor, id);
                if (id == FistItem) WeaponAudio.Invoke(actor, new object[] { null });
                Debug.Log("[NecroFists] bare hands: " + id);
            }
        }

        public static void Patch(Harmony harmony)
        {
            Type me = typeof(Fists);
            harmony.Patch(AccessTools.Method(typeof(Inventory), "CanDrop"), null, new HarmonyMethod(me, "CanDrop"));
            harmony.Patch(AccessTools.Method(typeof(Inventory), "SetEquippedItem"), new HarmonyMethod(me, "BeforeEquip"));
            harmony.Patch(AccessTools.Method(typeof(Inventory), "GetActiveEquippedFromActionDef"), null, new HarmonyMethod(me, "ItemForAction"));
            harmony.Patch(AccessTools.Method(typeof(Inventory), "GetActiveEquippedFromBone"), null, new HarmonyMethod(me, "ItemForInput"));
            harmony.Patch(AccessTools.Method(typeof(ThirdPersonCameraControl), "UpdateInput"),
                new HarmonyMethod(me, "InputBegin"), null, null, new HarmonyMethod(me, "InputEnd"), null);
            harmony.Patch(AccessTools.Method(typeof(Actor), "GetActionFromIntent"), null, new HarmonyMethod(me, "ChooseAction"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "PlayAction"), null, new HarmonyMethod(me, "AfterAction"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "_OnStrikeEnd"), null, new HarmonyMethod(me, "StrikeEnd"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "ApplyHitDamage"), new HarmonyMethod(me, "ScaleDamage"));
            harmony.Patch(AccessTools.Method(typeof(WeaponBody), "OnEnter"),
                new HarmonyMethod(me, "TouchBegin"), null, null, new HarmonyMethod(me, "SoftEnd"), null);
            harmony.Patch(AccessTools.Method(typeof(Actor), "ApplyImpactForce"),
                new HarmonyMethod(me, "PushBegin"), null, null, new HarmonyMethod(me, "SoftEnd"), null);
            harmony.Patch(AccessTools.Method(typeof(HBS.Nav.NavAgent), "ApplyRootMotion"),
                new HarmonyMethod(me, "StepBegin"), new HarmonyMethod(me, "StepEnd"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "NotifyWeaponKnockdown"), new HarmonyMethod(me, "NoKnockdown"));
        }

        // Последнее оружие или щит игра выбросить не давала. Сама выбрасывать их она умеет.
        public static void CanDrop(Inventory __instance, ItemDef def, ref bool __result)
        {
            if (__result || def == null) return;
            if (def.kind != ItemDef.Kind.Weapon && def.kind != ItemDef.Kind.Shield && def.kind != ItemDef.Kind.Ranged) return;
            List<Equippable> list;
            if (string.IsNullOrEmpty(def.boneRef) || !Equipped.Get(__instance).TryGetValue(def.boneRef, out list)) return;
            foreach (Equippable e in list)
                if (e != null && e.ItemDef != null && e.ItemDef.id == def.id) { __result = true; return; }
        }

        // Невидимое убираем до того, как в руке появится настоящее: удары у них могут быть общими.
        public static void BeforeEquip(Inventory __instance, Equippable equip, bool equipped)
        {
            if (!equipped || equip == null || equip.ItemDef == null) return;
            Hands h = Of(__instance);
            if (h == null) return;
            bool right = equip.ItemDef.boneRef == RightHand, left = equip.ItemDef.boneRef == LeftHand;
            if (right) h.RightFree = 0f;
            if (left) h.LeftFree = 0f;
            if (right && h.Fist != null) { h.Fist.Drop(); h.Fist = null; }
            if (left && h.Shove != null) { h.Shove.Drop(); h.Shove = null; }
        }

        public static void ItemForAction(Inventory __instance, ActionDef actionDef, ref Equippable __result)
        {
            if (__result != null || actionDef == null) return;
            Hands h = Of(__instance);
            if (IsFist(h, actionDef)) __result = Fist(h);
            else if (IsShove(h, actionDef)) __result = Shove(h);
        }

        public static void InputBegin() { inInput = true; }
        public static void InputEnd() { inInput = false; }

        public static void ItemForInput(Inventory __instance, string boneRef, ref Equippable __result)
        {
            if (!inInput || __result != null || boneRef != RightHand) return;
            WeaponBody fist = Fist(Of(__instance));
            if (fist != null) __result = fist;
        }

        // Кулаками только лёгкие удары с земли. Обе кнопки левой руки, если она пуста, это толчок.
        public static void ChooseAction(Actor __instance, ActionDef.IntentType intent, ref ActionDef __result)
        {
            Hands h = Of(__instance);
            if (h == null) return;
            if (Shove(h) != null && intent == ActionDef.IntentType.I3)
            {
                __result = __instance.GetActionFromIntent(ActionDef.IntentType.I4);
                return;
            }
            if (IsFist(h, __result) && (intent != ActionDef.IntentType.I1 || __result.inAir)) __result = null;
            if (IsShove(h, __result) && Time.time < h.ShoveReady) __result = null;
        }

        public static void AfterAction(Actor __instance, ActionDef def)
        {
            Hands h = Of(__instance);
            if (IsShove(h, def)) h.ShoveReady = Time.time + ShoveCooldown;
        }

        // Если удар прервали, игра снимает его со всего, что в руках, а про невидимое не знает.
        public static void StrikeEnd(Actor __instance, int index)
        {
            Hands h = Of(__instance);
            if (Fist(h) != null) Fist(h).SetStriking(false, index);
            if (Shove(h) != null) Shove(h).SetStriking(false, index);
        }

        public static void ScaleDamage(EffectContext context, ref float damageScale)
        {
            if (context == null) return;
            Hands h = Of(context.sourceActor);
            if (IsFist(h, context.sourceAction)) damageScale *= FistDamage;
            else if (IsShove(h, context.sourceAction)) damageScale = 0f;
        }

        public static void StepBegin(HBS.Nav.NavAgent __instance, ref Vector3 __state) { __state = Step.Get(__instance); }

        public static void StepEnd(HBS.Nav.NavAgent __instance, Vector3 __state)
        {
            foreach (KeyValuePair<Actor, Hands> p in heroes)
            {
                if (p.Key == null || !ReferenceEquals(p.Key.NavAgent, __instance)) continue;
                if (!p.Key.IsAttacking || !IsFist(p.Value, Current.Get(p.Key))) return;
                Vector3 step = Step.Get(__instance) - __state;
                step.x *= StepScale;
                step.z *= StepScale;
                Step.Set(__instance, __state + step);
                return;
            }
        }

        public static void TouchBegin(WeaponBody __instance, ref bool __state)
        {
            __state = soft;
            soft = ReferenceEquals(Fist(Of(__instance.Wielder)), __instance);
        }

        public static void PushBegin(EffectContext context, ref bool __state)
        {
            __state = soft;
            if (context != null) soft = IsFist(Of(context.sourceActor), context.sourceAction);
        }

        public static void SoftEnd(bool __state) { soft = __state; }

        public static bool NoKnockdown(Actor __instance, Vector3 force)
        {
            if (!soft) return true;
            Stagger.Invoke(__instance, new object[] { force });
            return false;
        }
    }
}
