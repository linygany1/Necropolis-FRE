using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HBS;
using Necro;
using NecroMods;
using UnityEngine;

namespace NecroShields
{
    // Щиты Нагуалей. Толчок заряженным щитом делает то же, что и сам Нагуаль, с которого он снят, и щит гаснет на 10 секунд.
    // Способность запускает только владелец героя, другим участникам её пересылает сама игра. Как ведут себя луч и шар,
    // у каждого участника решает этот же код.
    public static class Shields
    {
        class Power
        {
            public string Effects;      // действия из таблицы игры, те же, что у Нагуаля
            public string OnStrike;     // что бывает в месте попадания, тоже как у него
            public int Attack, Heft;    // и сила его удара
            public Color Glow;          // цвет его пламени
            public float Beam;          // сколько горит луч
        }

        static readonly Dictionary<string, Power> Powers = new Dictionary<string, Power>
        {
            { "NagualBuckler", new Power { Effects = "Shoot_NagualBeam", OnStrike = "Blast1", Heft = 2, Beam = 0.45f, Glow = new Color(0.15f, 2.6f, 2.1f, 2f) } },
            { "NagualSniperBuckler", new Power { Effects = "Shoot_NagualSniperBeam", OnStrike = "Blast1", Attack = 1, Heft = 5, Beam = 0.45f, Glow = new Color(3f, 1.4f, 0.05f, 2f) } },
            { "NagualSpinnerBuckler", new Power { Effects = "Shoot_NagualSpinnerBeam", OnStrike = "Blast5", Attack = 1, Heft = 3, Beam = 0.45f, Glow = new Color(3f, 0.12f, 0.08f, 2f) } },
            { "NagualHunterBuckler", new Power { Effects = "Shoot_NagualHunterBeam", OnStrike = "Blast1", Attack = 1, Heft = 2, Glow = new Color(0.4f, 2.6f, 0.1f, 2f) } },
            { "NagualWailerBuckler", new Power { Effects = Scream + "," + Shove, Heft = 5, Glow = new Color(1.3f, 0.25f, 3f, 2f) } },
        };

        const string Scream = "Shoot_NagualWailBlast_Dmg", Shove = "Shoot_NagualWailBlast_Push", PlainShove = "ShieldWailKnockback";
        const string Wave = "FX_AoE2";
        const float ScreamPower = 0.5f; // доля урона самого Нагуаля
        const float ExtraShove = 8f;    // у Нагуаля толчок 10
        const float ScreamReach = 5f, ScreamAngle = 35f, ScreamNear = 1.2f; // метры вперёд и градусы в каждую сторону
        const string Hand = "j_l_weapon", MoveSet = "ms-weapon-shield-buckler", Orb = "NagualHunterBeam";
        const float Cooldown = 10f;
        const float FlashTime = 0.6f, FadeTime = 0.25f;
        const float BeamReach = 50f;
        const float OrbSpeed = 12f, OrbTurn = 200f; // метров и градусов в секунду. У Нагуаля шар ползёт, и толку от него было бы мало
        const float OrbSight = 20f;

        class Hero
        {
            public readonly Dictionary<string, float> Ready = new Dictionary<string, float>();
            public readonly Glow Shield = new Glow();
        }

        class Beam
        {
            public Transform Origin;
            public Vector3 Forward;
            public Power Power;
            public float Start;
        }

        static readonly Field<Actor, ActionDef> Current = new Field<Actor, ActionDef>("currentAction");
        static readonly FieldInfo StateTag = AccessTools.Field(typeof(Actor), "currentBaseAnimStateTag"), AttackTag = AccessTools.Field(typeof(Actor), "tagIdAttack");
        static readonly Field<Laser, Transform> Source = new Field<Laser, Transform>("sourceTransform");
        static readonly Field<Laser, Vector3> Direction = new Field<Laser, Vector3>("direction");
        static readonly Field<Laser, Quaternion> StartRotation = new Field<Laser, Quaternion>("startRotation");
        static readonly Field<Laser, float> Growth = new Field<Laser, float>("speed"), Repeat = new Field<Laser, float>("strikeInterval"),
            Reach = new Field<Laser, float>("range");
        static readonly Field<WeaponBody, Rigidbody> Mass = new Field<WeaponBody, Rigidbody>("rigidBody");

        static readonly Dictionary<Actor, Hero> heroes = new Dictionary<Actor, Hero>();
        static readonly List<Actor> gone = new List<Actor>();
        static readonly Dictionary<Laser, Beam> beams = new Dictionary<Laser, Beam>();
        static readonly Dictionary<string, ActionDef> casts = new Dictionary<string, ActionDef>();
        static int world;
        static bool isStronger;

        public static void Patch(Harmony harmony)
        {
            Type me = typeof(Shields);
            world = 1 << LayerMask.NameToLayer("World");
            harmony.Patch(AccessTools.Method(typeof(Actor), "_OnStrikeStart"), null, new HarmonyMethod(me, "StrikeStart"));
            harmony.Patch(AccessTools.Method(typeof(Laser), "LateUpdate"), new HarmonyMethod(me, "BeamBegin"), null, null, new HarmonyMethod(me, "BeamEnd"), null);
            harmony.Patch(AccessTools.Method(typeof(Laser), "OnSetStrike"), new HarmonyMethod(me, "BeamStays"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "ApplyHitDamage"), new HarmonyMethod(me, "FullScream"));
            harmony.Patch(AccessTools.Method(typeof(EffectContext), "ShouldAffect"), null, new HarmonyMethod(me, "OnlyInFront"));
            harmony.Patch(AccessTools.Method(typeof(TrackingProjectile), "LateUpdate"), new HarmonyMethod(me, "FlyOrb"));
        }

        static WeaponBody Held(Actor actor, out Power power)
        {
            power = null;
            Inventory inv = Inventory.Get(actor.gameObject, true);
            WeaponBody shield = inv == null ? null : inv.GetActiveEquippedFromBone(Hand, true) as WeaponBody;
            return shield != null && shield.ItemDef != null && Powers.TryGetValue(shield.ItemDef.id, out power) ? shield : null;
        }

        static Hero Of(Actor actor)
        {
            Hero h;
            if (!heroes.TryGetValue(actor, out h)) heroes[actor] = h = new Hero();
            return h;
        }

        public static void Update()
        {
            DropSpentBeams();
            if (!isStronger && Game.Data != null) Strengthen();
            if (!LazySingletonBehavior<ActorManager>.HasInstance) return;
            foreach (Actor actor in LazySingletonBehavior<ActorManager>.Instance.Actors)
            {
                if (actor == null || !actor.IsPlayer || actor.Body == null) continue;
                Hero h = Of(actor);
                Power power = null;
                WeaponBody shield = null;
                if (actor.IsAlive) shield = Held(actor, out power);
                else h.Ready.Clear(); // после гибели щиты снова заряжены
                h.Shield.Hold(shield, power == null ? Color.black : power.Glow);
                if (shield == null) continue;
                float ready;
                h.Shield.Set(h.Ready.TryGetValue(shield.ItemDef.id, out ready) ? Charge(Time.time - ready) : Charge(100f));
            }
            foreach (Actor actor in heroes.Keys) if (actor == null || !actor.gameObject.activeInHierarchy) gone.Add(actor);
            foreach (Actor actor in gone)
            {
                heroes[actor].Shield.Hold(null, Color.black);
                heroes.Remove(actor);
            }
            gone.Clear();
        }

        // Заряжен: ровно светит и чуть дышит. Разряжен: обычный щит. passed: сколько прошло с тех пор, как он зарядился.
        static float Charge(float passed)
        {
            if (passed < 0f) return Mathf.Clamp01(1f - (Cooldown + passed) / FadeTime);
            float flash = Mathf.Clamp01(1f - passed / FlashTime);
            return Mathf.Clamp01(passed / 0.1f) * (1f + flash + 0.12f * Mathf.Sin(Time.time * 3f));
        }

        public static void Recharge() { foreach (Hero h in heroes.Values) h.Ready.Clear(); }

        // Щит пошёл вперёд.
        public static void StrikeStart(Actor __instance)
        {
            if (!__instance.IsPlayer || !__instance.IsAlive || !__instance.IsAttacking) return;
            ActionDef shove = Current.Get(__instance);
            if (shove == null || shove.intentType != ActionDef.IntentType.I4 || !shove.ContainsMoveSet(MoveSet)) return;
            Power power;
            WeaponBody shield = Held(__instance, out power);
            if (shield == null) return;
            string id = shield.ItemDef.id;
            Hero h = Of(__instance);
            float ready;
            if (h.Ready.TryGetValue(id, out ready) && Time.time < ready) return;
            h.Ready[id] = Time.time + Cooldown;
            if (!__instance.IsLocalPlayer) return;
            ActionDef cast = Cast(shove, id, power);
            GameEffectManager.ApplyEffects(cast.triggerEffects, __instance, shield, cast, null, __instance.Position);
            if (power.Effects.StartsWith(Scream)) // волна видна там же, где бьёт
                GameEffectManager.ApplyEffects(Effects(Wave), __instance, shield, cast, null, __instance.Position + __instance.Body.transform.forward * ScreamReach * 0.5f);
            CameraShakeEmitter.DoShake(__instance.Position, power.Beam > 0f ? 0.4f : 0.7f);
            Debug.Log("[NecroShields] power " + id);
        }

        // id у действия остаётся от толчка: его знают игры других участников.
        static ActionDef Cast(ActionDef shove, string shield, Power power)
        {
            string key = shove.id + "/" + shield;
            ActionDef cast;
            if (casts.TryGetValue(key, out cast)) return cast;
            cast = (ActionDef)AccessTools.Method(typeof(object), "MemberwiseClone").Invoke(shove, null);
            cast.triggerEffects = Effects(power.Effects);
            cast.strikeEffects = Effects(power.OnStrike);
            cast.attackMod = power.Attack;
            cast.heftMod = power.Heft;
            return casts[key] = cast;
        }

        static EffectDef[] Effects(string ids)
        {
            if (ids == null) return new EffectDef[0];
            return Array.ConvertAll(ids.Split(','), id => Game.Data.Effects.Get(id));
        }

        // Удары щитом игра сильно ослабляет. Луч и шар бьют сами по себе, а крик считается ударом щита.
        public static void FullScream(EffectContext context, ref float damageScale)
        {
            Power power;
            if (context.effectDef == null || context.effectDef.id != Scream || !IsOurs(context.sourceWeapon, out power)) return;
            Necro.Data.Stats.StatCollection mods = context.sourceWeapon.ItemDef.passiveMods;
            float left = mods == null ? 1f : 1f - mods.GetValue(Stats.DiminishedDamage) / 100f;
            if (left > 0f) damageScale *= ScreamPower / left;
        }

        // Крик щита отбрасывает дальше, чем крик самого Нагуаля.
        static void Strengthen()
        {
            isStronger = true;
            EffectDef shove = Game.Data.Effects.Get(Shove);
            GameEffectActorMethod usual = shove.actorMethod;
            shove.actorMethod = delegate(EffectContext context, Actor actor)
            {
                usual(context, actor);
                Power power;
                if (context.sourceActor != null && IsOurs(context.sourceWeapon, out power))
                    actor.AddVelocity(Vector3.ProjectOnPlane(actor.Position - context.sourcePoint, Vector3.up).normalized * ExtraShove);
            };
        }

        // У Нагуаля крик расходится во все стороны, у щита только вперёд. Обычный толчок щитом к крику не добавляем, иначе враг улетает за комнату.
        public static void OnlyInFront(EffectContext __instance, Actor candidate, ref bool __result)
        {
            Power power;
            if (!__result || __instance.effectDef == null) return;
            string effect = __instance.effectDef.id;
            if (effect != Scream && effect != Shove && effect != PlainShove) return;
            Actor hero = __instance.sourceActor;
            if (hero == null || hero.Body == null || !IsOurs(__instance.sourceWeapon, out power)) return;
            if (effect == PlainShove)
            {
                float ready;
                __result = !Of(hero).Ready.TryGetValue(__instance.sourceWeapon.ItemDef.id, out ready) || Time.time < ready - Cooldown || Time.time > ready - Cooldown + 0.6f;
                return;
            }
            Vector3 to = Vector3.ProjectOnPlane(candidate.Position - hero.Position, Vector3.up);
            float gap = to.magnitude - candidate.Radius;
            __result = gap < ScreamReach && (gap < ScreamNear ? Vector3.Angle(hero.Body.transform.forward, to) < 80f : Vector3.Angle(hero.Body.transform.forward, to) < ScreamAngle);
        }

        // ---- Луч

        static bool IsOurs(WeaponBody source, out Power power)
        {
            power = null;
            return source != null && source.ItemDef != null && Powers.TryGetValue(source.ItemDef.id, out power);
        }

        // Луч игра гасит вместе с концом удара, а сам толчок для него слишком короткий.
        public static bool BeamStays(Laser __instance, bool value)
        {
            Power power;
            return value || !IsOurs(__instance.sourceWeapon, out power);
        }

        // Ещё игра гасит луч, когда герой не бьёт. На время обновления самого луча считаем, что бьёт.
        public static bool BeamBegin(Laser __instance, out object __state)
        {
            __state = null;
            Power power;
            if (!IsOurs(__instance.sourceWeapon, out power)) return true;
            Actor hero = __instance.Wielder;
            Beam beam;
            beams.TryGetValue(__instance, out beam);
            if (hero == null || hero.Body == null || !hero.IsAlive || hero.IsKnockdown || beam != null && Time.time - beam.Start > power.Beam)
            {
                if (beam != null) { UnityEngine.Object.Destroy(beam.Origin.gameObject); beams.Remove(__instance); }
                __instance.OnSourceDespawn();
                return false;
            }
            if (beam == null)
            {
                beams[__instance] = beam = new Beam { Start = Time.time, Power = power, Origin = new GameObject("NecroShields beam").transform };
                beam.Origin.position = Center(__instance.sourceWeapon);
                beam.Forward = Aim(hero, beam.Origin.position);
                beam.Origin.rotation = Quaternion.LookRotation(beam.Forward);
                Source.Set(__instance, beam.Origin);
                StartRotation.Set(__instance, beam.Origin.rotation);
                // У красного Нагуаля луч короткий и вырастает почти за секунду. Здесь все лучи бьют сразу, далеко и один раз.
                Growth.Set(__instance, Mathf.Max(Growth.Get(__instance), 100f));
                Repeat.Set(__instance, 0f);
                Reach.Set(__instance, Mathf.Max(Reach.Get(__instance), BeamReach));
            }
            else beam.Origin.position = Center(__instance.sourceWeapon);
            Direction.Set(__instance, beam.Forward);
            __state = StateTag.GetValue(hero);
            StateTag.SetValue(hero, AttackTag.GetValue(hero));
            return true;
        }

        public static void BeamEnd(Laser __instance, object __state)
        {
            if (__state != null && __instance.Wielder != null) StateTag.SetValue(__instance.Wielder, __state);
        }

        static Vector3 Center(WeaponBody shield)
        {
            foreach (MeshRenderer r in shield.GetComponentsInChildren<MeshRenderer>())
                if (r.sharedMaterial != null) return r.bounds.center;
            return shield.transform.position;
        }

        // В захваченную цель, иначе в ближайшего врага впереди, иначе туда, куда смотрит камера.
        static Vector3 Aim(Actor hero, Vector3 from)
        {
            Actor target = Target(hero, 30f);
            if (target != null) return (Middle(target) - from).normalized;
            if (ThirdPersonCameraControl.HasInstance && ThirdPersonCameraControl.Instance.CharacterActor == hero)
            {
                Vector3 way = (ThirdPersonCameraControl.Instance.RaycastAimTarget(from, 8f) - from).normalized;
                if (Vector3.Angle(way, hero.Body.transform.forward) < 80f) return way;
            }
            return hero.Body.transform.forward;
        }

        static Vector3 Middle(Actor a) { return a.Position + Vector3.up * a.Height * 0.5f; }

        static Actor Target(Actor hero, float range)
        {
            Vector3 forward = hero.Body.transform.forward;
            Actor target = hero.TargetActor;
            if (target != null && target.IsAlive && hero.IsHostile(target)
                && Vector3.Angle(forward, Vector3.ProjectOnPlane(target.Position - hero.Position, Vector3.up)) < 80f) return target;
            TargetableObject found = hero.ScanForBestTarget(hero.Position + Vector3.up * hero.Height * 0.6f, forward, hero.Radius,
                null, false, false, Vector3.zero, range, 45f, 45f);
            return found == null ? null : found.actor;
        }

        // Луч мог погаснуть и без нас: щит выбросили или сменилась комната. Игра потом пустит в дело тот же объект.
        static void DropSpentBeams()
        {
            if (beams.Count == 0) return;
            foreach (Laser laser in new List<Laser>(beams.Keys))
            {
                if (laser != null && laser.isActiveAndEnabled && laser.sourceWeapon != null) continue;
                if (beams[laser].Origin != null) UnityEngine.Object.Destroy(beams[laser].Origin.gameObject);
                beams.Remove(laser);
            }
        }

        // ---- Шар. Сам он летит только за тем, кого захватил герой, а без цели сразу исчезает.

        static readonly Dictionary<TrackingProjectile, Vector3> orbs = new Dictionary<TrackingProjectile, Vector3>();

        public static bool FlyOrb(TrackingProjectile __instance)
        {
            Actor hero = __instance.Wielder;
            if (hero == null || !hero.IsPlayer || hero.Body == null || __instance.ItemDef == null || __instance.ItemDef.id != Orb) return true;
            Vector3 way;
            Vector3 place = __instance.transform.position;
            if (!orbs.TryGetValue(__instance, out way))
            {
                way = Aim(hero, place);
                foreach (TrackingProjectile old in new List<TrackingProjectile>(orbs.Keys)) if (old == null || !old.gameObject.activeInHierarchy) orbs.Remove(old);
            }
            Actor target = Prey(hero, place, way);
            if (target != null) way = Vector3.RotateTowards(way, (Middle(target) - place).normalized, OrbTurn * Mathf.Deg2Rad * Time.deltaTime, 0f);
            orbs[__instance] = way;
            Mass.Get(__instance).velocity = way * OrbSpeed;
            return false;
        }

        // Ближайший враг, который у шара не за спиной и не за стеной.
        static Actor Prey(Actor hero, Vector3 place, Vector3 way)
        {
            Actor best = null;
            float least = OrbSight;
            foreach (Actor a in LazySingletonBehavior<ActorManager>.Instance.Actors)
            {
                if (a == null || !a.IsAlive || a.Body == null || !hero.IsHostile(a)) continue;
                Vector3 to = Middle(a) - place;
                if (to.magnitude >= least || Vector3.Angle(way, to) > 100f || Physics.Raycast(place, to.normalized, to.magnitude, world)) continue;
                best = a;
                least = to.magnitude;
            }
            return best;
        }

        // ---- Свечение: глаза и рот маски. Прочее на щите этой краске не подчиняется.

        class Glow
        {
            static readonly Field<NecroLight, float> Intensity = new Field<NecroLight, float>("m_Intensity");
            static readonly Field<NecroLight, Color> Tint = new Field<NecroLight, Color>("m_Color");
            const float LightPower = 2f;

            readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
            readonly List<Renderer> faces = new List<Renderer>();
            readonly List<Color> plain = new List<Color>();
            readonly List<NecroLight> lights = new List<NecroLight>();
            readonly List<float> powers = new List<float>();
            readonly List<Color> tints = new List<Color>();
            WeaponBody held;
            Color glow;
            float now;

            public void Hold(WeaponBody shield, Color color)
            {
                if (ReferenceEquals(held, shield)) return;
                Set(0f); // отпущенный щит игра ещё отдаст кому-нибудь
                faces.Clear(); plain.Clear(); lights.Clear(); powers.Clear(); tints.Clear();
                held = shield;
                glow = color;
                if (shield == null) return;
                foreach (MeshRenderer r in shield.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (r.sharedMaterial == null || !r.sharedMaterial.HasProperty("_EmissionColor")) continue;
                    faces.Add(r);
                    plain.Add(r.sharedMaterial.GetColor("_EmissionColor"));
                }
                foreach (NecroLight l in shield.GetComponentsInChildren<NecroLight>(true))
                {
                    lights.Add(l);
                    powers.Add(Intensity.Get(l));
                    tints.Add(Tint.Get(l));
                }
            }

            public void Set(float k)
            {
                if (k == now) return;
                now = k;
                for (int i = 0; i < faces.Count; i++)
                {
                    if (faces[i] == null) continue;
                    faces[i].GetPropertyBlock(block);
                    block.SetColor("_EmissionColor", k <= 1f ? Color.Lerp(plain[i], glow, k) : glow * k);
                    faces[i].SetPropertyBlock(block);
                }
                for (int i = 0; i < lights.Count; i++)
                {
                    if (lights[i] == null) continue;
                    Intensity.Set(lights[i], powers[i] * Mathf.LerpUnclamped(1f, LightPower, k));
                    Tint.Set(lights[i], Color.Lerp(tints[i], glow / glow.maxColorComponent, k));
                    lights[i].UpdateShaderParams();
                }
            }
        }
    }
}
