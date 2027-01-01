using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HBS;
using HBS.Net;
using HBS.Pooling;
using HBS.Util;
using Necro;
using Necro.FX;
using NecroMods;
using UnityEngine;

namespace NecroWorld
{
    // Медноголовый стоит внутри невидимого куба, и всё, чем его бьют, попадает в стенку этого куба.
    // Стенка и сообщает об атаке. Дальше он терпит всё меньше: две реплики, три рыцаря, луч из глаза, а на пятый раз
    // смертельный луч, и снова сначала. Если его не трогать, он понемногу успокаивается.
    // Тот, кто раз за разом доводит его до рыцарей и ждёт, пока он остынет, на третий раз получит рыцарей со смертельным
    // глазом, а на четвёртый сразу смертельный луч. Лучи бьют по всем игрокам, кто бы его ни злил.
    // Считает атаки и призывает рыцарей только хозяин игры, луч каждый участник рисует у себя сам.
    public static class BrazenHead
    {
        const float Calm = 5f;          // столько он не замечает новых атак после каждого ответа
        const float Cooling = 15f;      // если столько его не трогать, злость убавляется на один шаг
        const float BombRadius = 1.5f;  // бомба, взорвавшаяся не дальше этого от стенки, тоже атака
        const string KnightId = "ClockworkKnightSoldier", EyeKnightId = "DeathEyeClockworkKnight";
        const float KnightGap = 2.6f;
        const int KnightCount = 3, KnightLevel = 1; // с первым уровнем игра и сама выпускает врагов
        const string BeamItem = "DeathBeam";        // вид и звук луча берём у глаза рыцаря
        const float SpeechTime = 1.2f, AimTime = 0.6f, ShotTime = 0.6f, NextShot = 0.4f;
        const float AimWidth = 0.08f, ShotWidth = 0.9f, DeadlyWidth = 1.5f;
        const float WrathTime = 3f;     // столько всё трясётся перед смертельным лучом
        const float LordFall = 7f;      // с такой силой игра трясёт камеру, когда падает Лорд Заводных Рыцарей
        const float WrathRange = 80f;   // дальше от него тряску не чувствуют
        static readonly Color RedEye = new Color(3f, 0.06f, 0.03f, 1.5f);
        static readonly Color RedBeam = new Color(1f, 0.03f, 0.02f, 1f);
        const float GlowTime = 1.6f;    // столько рыцари светятся при появлении
        static readonly Color KnightGlow = new Color(0.3f, 1.35f, 1.1f, 1f); // цвет искр телепорта, но ярче

        // Сообщения игрокам. Свои номера игра считает до 11, незнакомые пропускает.
        const byte Mark = 177;
        const byte Mood = 1, Appear = 2, Shoot = 3, Wrath = 4, Kill = 5;

        class Head
        {
            public BrazenHeadActor Actor;
            public Collider Wall;
            public int Stage;       // сколько раз он уже ответил
            public int Peaks;       // сколько раз его доводили до рыцарей, с последнего смертельного луча
            public float Ready;     // раньше этого времени новых атак не замечает
            public float Touched;   // когда его трогали в последний раз, замечено это или нет
            public bool IsRed;
            public Pieces Pieces;
            public readonly List<Actor> Attackers = new List<Actor>();
        }

        // Удар задел стенку. Засчитываем чуть позже: если тем же взмахом бьют врага, это не атака на Медноголового.
        class Touch
        {
            public Head Head;
            public WeaponBody Weapon;
            public Actor Attacker;
            public float Time;
        }

        static readonly Field<WeaponBody, bool> Striking = new Field<WeaponBody, bool>("striking");
        static readonly Field<WeaponBody, HashSet<Actor>> Struck = new Field<WeaponBody, HashSet<Actor>>("strikeSet");
        static readonly Field<Laser, GameObject> HitFlash = new Field<Laser, GameObject>("laserHitFXPrefab");
        static readonly Field<Actor, BasicCreatureAI> Mind = new Field<Actor, BasicCreatureAI>("thisAI");
        static readonly Field<BrazenHeadActor, HBS.Signaling.Signaler> Calmed = new Field<BrazenHeadActor, HBS.Signaling.Signaler>("bhHappy"),
            Irritated = new Field<BrazenHeadActor, HBS.Signaling.Signaler>("bhIrritated"),
            Angry = new Field<BrazenHeadActor, HBS.Signaling.Signaler>("bhAngry");
        static readonly MethodInfo Knockdown = AccessTools.Method(typeof(Actor), "NotifyWeaponKnockdown");

        static readonly List<Head> heads = new List<Head>();
        static readonly List<Touch> touches = new List<Touch>();
        static MonoBehaviour runner;
        static int world;
        static float nextLook;

        static bool IsHost
        {
            get { return LazySingletonBehavior<NetworkManager>.HasInstance && LazySingletonBehavior<NetworkManager>.Instance.IsSimulationServer; }
        }

        public static void Patch(Harmony harmony, MonoBehaviour plugin)
        {
            runner = plugin;
            world = LayerMask.NameToLayer("World");
            Type me = typeof(BrazenHead);
            harmony.Patch(AccessTools.Method(typeof(WeaponBody), "OnEnter"), new HarmonyMethod(me, "WeaponTouch"));
            harmony.Patch(AccessTools.Method(typeof(Projectile), "Hit"), new HarmonyMethod(me, "BombBurst"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "Receive"), new HarmonyMethod(me, "Receive"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "DropLoot"), new HarmonyMethod(me, "LootBegin"), null, null, new HarmonyMethod(me, "LootEnd"), null);
            harmony.Patch(AccessTools.Method(typeof(DataManager), "CreateItemsFromTables"), null, new HarmonyMethod(me, "NoWeapons"));
        }

        public static void Update()
        {
            if (Time.time >= nextLook)
            {
                nextLook = Time.time + 1f;
                Look();
            }
            for (int i = touches.Count - 1; i >= 0; i--)
            {
                Touch t = touches[i];
                bool enemy = t.Weapon != null && Struck.Get(t.Weapon).Count > 0;
                if (!enemy && Time.time < t.Time) continue;
                touches.RemoveAt(i);
                if (!enemy) Attacked(t.Head, t.Attacker);
            }
            foreach (Head h in heads)
                if (h.Stage > 0 && h.Actor != null && Time.time > h.Ready && Time.time - h.Touched > Cooling && IsHost) CoolDown(h);
        }

        // Игра уже расставила его части для этого кадра.
        public static void LateUpdate() { foreach (Head h in heads) if (h.Actor != null) h.Pieces.Gather(); }

        static void CoolDown(Head head)
        {
            head.Touched = Time.time;
            head.Stage--;
            if (head.Stage == 0) head.Attackers.Clear();
            SetMood(head, AnyPlayer(), MoodAfter(head.Stage));
            Debug.Log("[NecroWorld] brazen head cooled down to " + head.Stage);
        }

        static Actor[] Players()
        {
            List<Actor> players = new List<Actor>();
            foreach (Actor a in LazySingletonBehavior<ActorManager>.Instance.Actors) if (a != null && a.IsPlayer && a.IsAlive && a.Body != null) players.Add(a);
            return players.ToArray();
        }

        static Actor AnyPlayer()
        {
            foreach (Actor a in LazySingletonBehavior<ActorManager>.Instance.Actors) if (a != null && a.IsPlayer) return a;
            return null;
        }

        // Второй ответ делает его беспокойным, и таким он остаётся до четвёртого. С четвёртого злится по-настоящему.
        static char MoodAfter(int answers) { return answers < 2 ? 'h' : answers < 4 ? 'i' : 'a'; }

        // Комнаты появляются и исчезают по ходу игры, поэтому список голов время от времени сверяем.
        static void Look()
        {
            for (int i = heads.Count - 1; i >= 0; i--) if (heads[i].Actor == null) heads.RemoveAt(i);
            if (summoned.Count > 0) summoned.RemoveWhere(k => k == null);
            if (!LazySingletonBehavior<EnemyDirector>.HasInstance) return;
            foreach (BrazenHeadActor actor in LazySingletonBehavior<EnemyDirector>.Instance.bhActorList)
            {
                if (actor == null) continue;
                Head head = heads.Find(h => h.Actor == actor);
                if (head == null) heads.Add(head = new Head { Actor = actor, Pieces = new Pieces(actor) });
                head.Pieces.Remember();
                if (head.Wall != null) continue;
                foreach (Collider c in Physics.OverlapSphere(Eye(actor).position, 0.5f, 1 << world))
                    if (c is BoxCollider) { head.Wall = c; Debug.Log("[NecroWorld] brazen head: " + c.name); break; }
            }
        }

        static Transform Eye(BrazenHeadActor head)
        {
            foreach (Transform t in head.GetComponentsInChildren<Transform>(true)) if (t.name == "j_eye") return t;
            return head.transform;
        }

        static Head Nearest(Vector3 position)
        {
            Look();
            Head best = null;
            foreach (Head h in heads)
                if (best == null || (h.Actor.transform.position - position).sqrMagnitude < (best.Actor.transform.position - position).sqrMagnitude) best = h;
            return best;
        }

        // Удар, стрела или луч посоха коснулись чего-то.
        public static void WeaponTouch(WeaponBody __instance, Collider other)
        {
            if (heads.Count == 0 || other == null || other.gameObject.layer != world || !Striking.Get(__instance)) return;
            Head head = heads.Find(h => ReferenceEquals(h.Wall, other));
            Actor attacker = __instance.Wielder;
            if (head == null || attacker == null || !attacker.IsPlayer || !IsHost) return;
            if (__instance is Projectile || __instance is Laser) { Attacked(head, attacker); return; }
            if (Struck.Get(__instance).Count > 0 || touches.Exists(t => t.Weapon == __instance)) return;
            touches.Add(new Touch { Head = head, Weapon = __instance, Attacker = attacker, Time = Time.time + 0.2f });
        }

        // Бомба может упасть на пол у самой стенки и её не задеть.
        public static void BombBurst(Projectile __instance, Vector3 position)
        {
            if (heads.Count == 0 || !IsBomb(__instance.ItemDef)) return;
            Actor attacker = __instance.Wielder;
            if (attacker == null || !attacker.IsPlayer || !IsHost) return;
            foreach (Head h in heads)
                if (h.Wall != null && h.Wall.bounds.SqrDistance(position) <= BombRadius * BombRadius) { Attacked(h, attacker); return; }
        }

        static bool IsBomb(ItemDef item) { return item != null && item.id.IndexOf("bomb", StringComparison.OrdinalIgnoreCase) >= 0; }

        static void Attacked(Head head, Actor attacker)
        {
            if (head.Actor == null || attacker == null) return;
            head.Touched = Time.time;
            bool calm = Time.time < head.Ready;
            // На тех, кто бил, пойдут рыцари.
            if ((!calm || head.Stage > 0) && !head.Attackers.Contains(attacker)) head.Attackers.Add(attacker);
            if (calm) return;
            head.Ready = Time.time + Calm;
            int answer = head.Stage + 1;
            if (answer == 3 && ++head.Peaks > 3) answer = 5;
            bool tricked = answer == 3 && head.Peaks == 3;
            if (answer == 5) head.Peaks = 0;
            head.Stage = answer % Phrases.Answers.Length;
            Phrases.Say(tricked ? Phrases.Taunts : Phrases.Answers[answer - 1], attacker);
            Debug.Log("[NecroWorld] brazen head attacked, answer " + answer + ", peaks " + head.Peaks + ", attackers " + head.Attackers.Count);
            SetMood(head, attacker, MoodAfter(answer));
            if (answer == 3) runner.StartCoroutine(Knights(tricked ? EyeKnightId : KnightId, attacker, head.Attackers.ToArray()));
            if (answer < 4) return;
            head.Attackers.Clear();
            Actor[] targets = Players();
            bool deadly = answer == 5;
            float shots = targets.Length * (AimTime + ShotTime + NextShot);
            if (deadly)
            {
                head.Ready = Time.time + WrathTime + shots + Calm;
                Send(attacker, Wrath, null, 0);
                runner.StartCoroutine(Rage(head));
            }
            else head.Ready = Time.time + shots + Calm;
            runner.StartCoroutine(Punish(head, targets, deadly));
        }

        static void SetMood(Head head, Actor about, char mood)
        {
            Feel(head, mood);
            if (about != null) Send(about, Mood, s => s.PutByte((byte)mood), Serialization.STORAGE_SPACE_BYTE);
        }

        // h спокоен, i раздражён, a злится: от этого зависят его движения. Свет глаза настроен не во всех комнатах.
        static void Feel(Head head, char mood)
        {
            if (mood != 'a') head.IsRed = false;
            Animator animator = head.Actor.GetComponent<Animator>();
            if (animator != null) animator.SetInteger("AwareState", mood == 'h' ? 0 : mood == 'i' ? 1 : 2);
            if ((mood == 'h' ? Calmed : mood == 'i' ? Irritated : Angry).Get(head.Actor) != null) head.Actor.PlayHappinessEmotion(mood);
        }

        // ---- Для окна проверки

        public static void Run(IEnumerator routine) { runner.StartCoroutine(routine); }

        // Сколько до ближайшего, меньше нуля: поблизости его нет.
        public static float Distance(Actor hero)
        {
            Head head = heads.Count == 0 ? null : Nearest(hero.Position);
            return head == null || head.Wall == null ? -1f : Mathf.Sqrt(head.Wall.bounds.SqrDistance(hero.Position));
        }

        // Ответить сразу, не дожидаясь, пока он снова обратит внимание. stage: с нуля, peaks: сколько раз его уже доводили.
        public static void Provoke(Actor hero, int stage, int peaks)
        {
            Head head = Nearest(hero.Position);
            if (head == null || !IsHost) return;
            head.Stage = stage;
            head.Peaks = peaks;
            head.Ready = 0f;
            Attacked(head, hero);
        }

        // Как будто его 15 секунд не трогали.
        public static void Wait(Actor hero)
        {
            Head head = Nearest(hero.Position);
            if (head == null || !IsHost || head.Stage == 0 || head.IsRed) return;
            head.Ready = 0f;
            CoolDown(head);
        }

        public static void Calmly(Actor hero)
        {
            Head head = Nearest(hero.Position);
            if (head == null || !IsHost) return;
            head.Stage = 0;
            head.Peaks = 0;
            head.Ready = 0f;
            head.Attackers.Clear();
            head.IsRed = false;
            SetMood(head, hero, 'h');
        }

        // Поставить героя перед стенкой, лицом к голове.
        public static void Approach(Actor hero)
        {
            Head head = Nearest(hero.Position);
            if (head == null || head.Wall == null) return;
            Vector3 eye = Eye(head.Actor).position, way = eye - head.Wall.bounds.center;
            way.y = 0f;
            way = Mathf.Abs(way.x) > Mathf.Abs(way.z) ? new Vector3(Mathf.Sign(way.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(way.z));
            float front;
            if (!head.Wall.bounds.IntersectRay(new Ray(eye + way * 100f, -way), out front)) return;
            foreach (float back in new[] { 2.5f, 1.5f, 4f, 6f })
            {
                Vector3 above = eye + way * (100f - front + back);
                if (!Physics.Raycast(above, Vector3.down, out hit, 40f, 1 << world) || hit.normal.y < 0.7f) continue;
                hero.Teleport(hit.point + Vector3.up * 0.1f, Quaternion.LookRotation(-way), true, true, false);
                return;
            }
        }

        // ---- Рыцари

        static IEnumerator Knights(string id, Actor attacker, Actor[] targets)
        {
            yield return new WaitForSeconds(SpeechTime);
            if (attacker == null || !attacker.IsAlive)
            {
                attacker = Array.Find(targets, t => t != null && t.IsAlive);
                if (attacker == null) yield break;
            }
            Vector3 center = attacker.Position;
            List<Vector3> places = Places(attacker);
            for (int i = 0; i < places.Count; i++)
            {
                Actor target = targets[i % targets.Length];
                if (target == null || !target.IsAlive) target = attacker;
                Vector3 look = center - places[i];
                look.y = 0f;
                LazySingletonBehavior<ActorManager>.Instance.Spawn(id, KnightLevel, (Actor.Faction)1, places[i],
                    Quaternion.LookRotation(look), knight => runner.StartCoroutine(Enter(knight, target)));
            }
        }

        // Из призванных рыцарей выпадает всё, кроме оружия. Иначе Медноголового злили бы ради мечей.
        static readonly HashSet<Actor> summoned = new HashSet<Actor>();
        static bool isUnarmed;

        public static void LootBegin(Actor __instance) { isUnarmed = summoned.Remove(__instance); }

        public static Exception LootEnd(Exception __exception)
        {
            isUnarmed = false;
            return __exception;
        }

        public static void NoWeapons(List<Item> __result)
        {
            if (!isUnarmed || __result == null) return;
            int taken = __result.RemoveAll(i => i.def != null && (i.def.kind == ItemDef.Kind.Weapon || i.def.kind == ItemDef.Kind.Ranged || i.def.kind == ItemDef.Kind.Shield));
            Debug.Log("[NecroWorld] summoned knight dropped no weapon, removed " + taken);
        }

        static IEnumerator Enter(Actor knight, Actor target)
        {
            if (knight != null) summoned.Add(knight);
            float end = Time.time + 10f;
            while (knight != null && (knight.Body == null || Mind.Get(knight) == null) && Time.time < end) yield return null;
            if (knight == null || knight.Body == null) yield break;
            Vector3 place = knight.Position;
            ShowAppear(place);
            runner.StartCoroutine(Glow(knight));
            if (target != null) Send(target, Appear, s => s.PutVector3(place), Serialization.STORAGE_SPACE_VECTOR3);
            BasicCreatureAI mind = Mind.Get(knight);
            if (mind != null && target != null) mind.ApplyAggro(target, 1000f);
        }

        // Перед игроком, а если там стена, то по сторонам от него.
        public static List<Vector3> Places(Actor player)
        {
            Vector3 chest = player.Position + Vector3.up, forward = player.Body.transform.forward;
            forward.y = 0f;
            forward.Normalize();
            List<Vector3> places = new List<Vector3>();
            foreach (float distance in new[] { 3.5f, 2.5f, 5f })
                foreach (float angle in new[] { 0f, 50f, -50f, 100f, -100f, 150f, -150f })
                {
                    if (places.Count == KnightCount) return places;
                    Vector3 way = Quaternion.Euler(0f, angle, 0f) * forward;
                    if (Physics.SphereCast(chest, 0.5f, way, out hit, distance + 0.6f, 1 << world)) continue;
                    if (!Physics.Raycast(chest + way * distance + Vector3.up, Vector3.down, out hit, 4f, 1 << world) || hit.normal.y < 0.7f) continue;
                    Vector3 place = hit.point + Vector3.up * 0.1f;
                    if (places.Exists(p => (p - place).sqrMagnitude < KnightGap * KnightGap)) continue;
                    places.Add(place);
                }
            while (places.Count < KnightCount) places.Add(player.Position - forward * (1.5f + places.Count));
            return places;
        }

        static RaycastHit hit;

        static void ShowAppear(Vector3 place)
        {
            FXPayload effect = GlobalFXBank.GetPayloadForId("teleport_destination");
            if (effect != null && effect.group != null) effect.group.gameObject.Spawn(place);
        }

        // Рыцарь появляется светящимся силуэтом и постепенно становится обычным.
        static IEnumerator Glow(Actor knight)
        {
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            Renderer[] parts = knight.Body.GetComponentsInChildren<Renderer>(true);
            for (float t = 0f; ; t += Time.deltaTime)
            {
                float left = Mathf.Clamp01(1f - t / GlowTime);
                Color color = KnightGlow;
                color.a = 0.85f * Mathf.SmoothStep(0f, 1f, left * 1.3f);
                foreach (Renderer r in parts)
                {
                    if (r == null || r.sharedMaterial == null || !r.sharedMaterial.HasProperty("_OverlayColor")) continue;
                    r.GetPropertyBlock(block);
                    block.SetColor("_OverlayColor", color);
                    r.SetPropertyBlock(block);
                }
                if (left <= 0f) yield break;
                yield return null;
            }
        }

        // У других участников сам рыцарь может прийти чуть позже известия о нём.
        static IEnumerator GlowAt(Vector3 place)
        {
            for (float end = Time.time + 3f; Time.time < end; )
            {
                foreach (Actor a in LazySingletonBehavior<ActorManager>.Instance.Actors)
                    if (a != null && a.Body != null && a.ActorDef != null && (a.ActorDef.id == KnightId || a.ActorDef.id == EyeKnightId) && (a.Position - place).sqrMagnitude < 2f)
                    {
                        runner.StartCoroutine(Glow(a));
                        yield break;
                    }
                yield return null;
            }
        }

        // ---- Гнев: глаз краснеет, и земля трясётся, пока он не выстрелит

        static IEnumerator Rage(Head head)
        {
            head.IsRed = true;
            runner.StartCoroutine(Redden(head));
            for (float end = Time.time + WrathTime + AimTime; Time.time < end && head.IsRed && head.Actor != null; )
            {
                float passed = WrathTime + AimTime - (end - Time.time);
                // Толчки накладываются: за секунду тряска вырастает до той, что бывает от падения Лорда Заводных Рыцарей.
                Shake(head, Mathf.Lerp(0.04f, 0.2f, passed), 2.5f);
                yield return new WaitForSeconds(0.25f);
            }
        }

        static void Shake(Head head, float power, float time)
        {
            if (!ThirdPersonCameraControl.HasInstance) return;
            Actor hero = ThirdPersonCameraControl.Instance.CharacterActor;
            if (hero != null && (hero.Position - head.Actor.transform.position).sqrMagnitude < WrathRange * WrathRange) CameraShakeEmitter.DoShake(power, time);
        }

        static IEnumerator Redden(Head head)
        {
            List<Renderer> eyes = new List<Renderer>();
            foreach (Renderer r in head.Actor.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterial != null && r.sharedMaterial.IsKeywordEnabled("_EMISSION") && r.sharedMaterial.HasProperty("_EmissionColor")) eyes.Add(r);
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            for (float red = 0f; ; )
            {
                red = Mathf.MoveTowards(red, head.IsRed ? 1f : 0f, Time.deltaTime / 0.8f);
                foreach (Renderer r in eyes)
                {
                    if (r == null) yield break;
                    r.GetPropertyBlock(block);
                    block.SetColor("_EmissionColor", Color.Lerp(r.sharedMaterial.GetColor("_EmissionColor"), RedEye, red));
                    r.SetPropertyBlock(block);
                }
                if (red <= 0f && !head.IsRed) yield break;
                yield return null;
            }
        }

        // ---- Луч

        static IEnumerator Punish(Head head, Actor[] targets, bool deadly)
        {
            yield return new WaitForSeconds(deadly ? WrathTime : SpeechTime);
            foreach (Actor target in targets)
            {
                if (head.Actor == null) yield break;
                if (target == null || !target.IsAlive || target.Body == null) continue;
                // Игрок может быть далеко, где самой головы у него нет, поэтому место глаза сообщаем.
                Vector3 eye = Eye(head.Actor).position;
                Send(target, deadly ? Kill : Shoot, s => s.PutVector3(eye), Serialization.STORAGE_SPACE_VECTOR3);
                runner.StartCoroutine(Beam(head.Actor, eye, target, deadly));
                yield return new WaitForSeconds(AimTime + ShotTime + NextShot);
            }
            if (!deadly) yield break; // злость остаётся, пока он не остынет
            yield return new WaitForSeconds(1.5f);
            if (head.Actor != null) SetMood(head, AnyPlayer(), MoodAfter(head.Stage));
        }

        static IEnumerator Beam(BrazenHeadActor head, Vector3 from, Actor target, bool deadly)
        {
            Item item = new Item(NecroMods.Game.Data.Items.Get(BeamItem));
            GameObject beam = null;
            bool ready = false;
            item.SpawnPrefab(false, null, Vector3.zero, Quaternion.identity, delegate(GameObject shared)
            {
                // Своя копия: общую игра отдаёт рыцарям.
                if (shared != null) beam = UnityEngine.Object.Instantiate(shared);
                item.DespawnPrefab();
                ready = true;
            });
            float end = Time.time + 3f;
            while (!ready && Time.time < end) yield return null;
            LineRenderer line = null;
            GameObject flash = null;
            FXGroup group = null;
            Transform eye = head == null ? null : Eye(head);
            if (beam != null)
            {
                Laser laser = beam.GetComponent<Laser>();
                laser.enabled = false; // сам он целится и ранит, а здесь нужен только вид
                flash = HitFlash.Get(laser);
                line = beam.GetComponentInChildren<LineRenderer>(true);
                group = beam.GetComponentInChildren<FXGroup>(true);
                if (deadly && line != null && line.sharedMaterial != null && line.sharedMaterial.HasProperty("_Color")) line.material.SetColor("_Color", RedBeam);
                beam.name = "NecroWorld beam";
                beam.transform.position = from;
                beam.SetActive(true);
                if (group != null) group.Play(false);
            }
            Sound("SharedFX_play_OnLaserWarmup", Chest(target), 1.5f);
            bool struck = false;
            Vector3 aim = Chest(target);
            for (float t = 0f; t < AimTime + ShotTime; t += Time.deltaTime)
            {
                if (target != null && target.Body != null) aim = Chest(target);
                if (eye != null) from = eye.position;
                if (line != null)
                {
                    float width = t < AimTime ? AimWidth * (1f + t / AimTime) : (deadly ? DeadlyWidth : ShotWidth) * Mathf.Clamp01((AimTime + ShotTime - t) / (ShotTime * 0.5f));
                    line.enabled = true;
                    line.SetWidth(width, width);
                    line.SetPosition(0, from);
                    line.SetPosition(1, aim);
                }
                if (!struck && t >= AimTime)
                {
                    struck = true;
                    Strike(from, target, aim, flash, deadly);
                }
                yield return null;
            }
            if (group != null) group.Stop();
            if (deadly && line != null) UnityEngine.Object.Destroy(line.material); // это была своя копия
            if (beam != null) UnityEngine.Object.Destroy(beam);
        }

        // Звуки самой игры, но громче: луч рыцаря рассчитан на слабый выстрел.
        static void Sound(string name, Vector3 place, float volume)
        {
            GameObject emitter = new GameObject("NecroWorld " + name);
            emitter.transform.position = place;
            emitter.AddComponent<AkGameObj>();
            AkSoundEngine.SetGameObjectOutputBusVolume(emitter, volume);
            if (AkSoundEngine.PostEvent(name, emitter) == 0) Debug.Log("[NecroWorld] no sound " + name);
            UnityEngine.Object.Destroy(emitter, 4f);
        }

        static Vector3 Chest(Actor target) { return target.Position + Vector3.up * 1.1f; }

        static void Strike(Vector3 from, Actor target, Vector3 aim, GameObject flash, bool deadly)
        {
            if (flash != null)
            {
                GameObject own = UnityEngine.Object.Instantiate(flash);
                own.transform.position = aim;
                own.SetActive(true);
                FXGroup group = own.GetComponent<FXGroup>();
                if (group != null) group.Play(false);
                UnityEngine.Object.Destroy(own, 2f);
            }
            Sound("clockwork_knight_play_laser", aim, 2.5f);
            Sound("SharedFX_play_OnLaser", aim, 2f);
            Sound("clockwork_lord_sphere_explodes", aim, 2f);
            CameraShakeEmitter.DoShake(aim, deadly ? LordFall : 1f);
            // Здоровьем и падением героя распоряжается только игра его владельца.
            if (target == null || !target.IsAlive || !target.IsLocalPlayer) return;
            if (deadly)
            {
                Debug.Log("[NecroWorld] brazen head deadly beam");
                target.Kill(true, true, null, true, false); // так же, как от обычного удара
                return;
            }
            if (target.Get(Stats.Health) > 1f) target.Set(Stats.Health, 1f);
            Vector3 push = target.Position - from;
            push.y = 0f;
            Knockdown.Invoke(target, new object[] { push.normalized * 10f });
            Debug.Log("[NecroWorld] brazen head beam");
        }

        // ---- Сеть. Сообщение идёт от имени героя, о котором речь: так все поймут, о ком оно.

        static void Send(Actor about, byte kind, Action<SerializationStream> more, int size)
        {
            NetworkManager net = LazySingletonBehavior<NetworkManager>.Instance;
            if (!net.IsSimulationServer || !net.IsMultiplayer) return;
            SerializationStream s = ObjectDataRouter.Singleton.GetRoutedBuffer(about, Serialization.STORAGE_SPACE_BYTE * 2 + size);
            if (s == null) return;
            s.PutByte(Mark);
            s.PutByte(kind);
            if (more != null) more(s);
            net.SendReliable(s);
        }

        public static bool Receive(Actor __instance, SerializationStream stream, bool __runOriginal)
        {
            if (!__runOriginal) return false; // сообщение уже разобрал другой мод
            if (!Game.IsOurs(stream, Mark)) return true;
            byte kind = stream.GetByte();
            if (IsHost) return false;
            Head head = Nearest(__instance.Position);
            if (kind == Mood)
            {
                char mood = (char)stream.GetByte();
                if (head != null) Feel(head, mood);
            }
            else if (kind == Appear)
            {
                Vector3 place = stream.GetVector3();
                ShowAppear(place);
                runner.StartCoroutine(GlowAt(place));
            }
            else if (kind == Wrath && head != null) runner.StartCoroutine(Rage(head));
            else if (kind == Shoot || kind == Kill)
            {
                Vector3 eye = stream.GetVector3();
                if (head != null && (Eye(head.Actor).position - eye).sqrMagnitude > 25f) head = null; // это другая голова
                if (__instance.Body != null) runner.StartCoroutine(Beam(head == null ? null : head.Actor, eye, __instance, kind == Kill));
            }
            return false;
        }
    }
}
