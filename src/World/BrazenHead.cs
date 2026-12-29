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
using UnityEngine;

namespace NecroWorld
{
    // Медноголовый стоит внутри невидимого куба, и всё, чем его бьют, попадает в стенку этого куба.
    // Стенка и сообщает об атаке. Дальше он терпит всё меньше: две реплики, три рыцаря, луч из глаза, и снова сначала.
    // Считает атаки и призывает рыцарей только хозяин игры, луч каждый участник рисует у себя сам.
    public static class BrazenHead
    {
        static readonly string[][] Lines =
        {
            new[] { "Что?", "Что это было?", "Ты это случайно?", "Щекотно", "Осторожнее" },
            new[] { "Хватит", "Прекрати", "Предупреждаю", "Не делай так больше" },
            new[] { "Я предупреждал", "Я сказал ХВАТИТ", "Я что, шутка для тебя?", "Надо преподать тебе урок", "Не зли меня" },
            new[] { "Ну что же, я пытался тебя остановить", "Ты наказан.", "Уймись.", "Сидеть." }
        };

        const float Calm = 5f;          // столько он не замечает новых атак после каждого ответа
        const float BombRadius = 1.5f;  // бомба, взорвавшаяся не дальше этого от стенки, тоже атака
        const string KnightId = "ClockworkKnightSoldier";
        const int KnightCount = 3, KnightLevel = 1; // с первым уровнем игра и сама выпускает врагов
        const string BeamItem = "DeathBeam";        // вид и звук луча берём у глаза рыцаря
        const float SpeechTime = 1.2f, AimTime = 0.6f, ShotTime = 0.6f, NextShot = 0.4f;
        const float AimWidth = 0.08f, ShotWidth = 0.9f;

        // Сообщения игрокам. Свои номера игра считает до 11, незнакомые пропускает.
        const byte Mark = 177;
        const byte Mood = 1, Appear = 2, Shoot = 3;

        class Head
        {
            public BrazenHeadActor Actor;
            public Collider Wall;
            public int Stage;
            public float Ready;
            public string Said;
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
        }

        // Комнаты появляются и исчезают по ходу игры, поэтому список голов время от времени сверяем.
        static void Look()
        {
            for (int i = heads.Count - 1; i >= 0; i--) if (heads[i].Actor == null) heads.RemoveAt(i);
            if (!LazySingletonBehavior<EnemyDirector>.HasInstance) return;
            foreach (BrazenHeadActor actor in LazySingletonBehavior<EnemyDirector>.Instance.bhActorList)
            {
                if (actor == null) continue;
                Head head = heads.Find(h => h.Actor == actor);
                if (head == null) heads.Add(head = new Head { Actor = actor });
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
            bool calm = Time.time < head.Ready;
            // Кто бил, пока он ещё терпит, тоже получит луч.
            if ((!calm || head.Stage > 0) && !head.Attackers.Contains(attacker)) head.Attackers.Add(attacker);
            if (calm) return;
            head.Ready = Time.time + Calm;
            int stage = head.Stage;
            head.Stage = (stage + 1) % Lines.Length;
            Say(head, Lines[stage]);
            Debug.Log("[NecroWorld] brazen head attacked, answer " + (stage + 1) + ", attackers " + head.Attackers.Count);
            if (stage == 0) return;
            SetMood(head, attacker, stage == 1 ? 'i' : 'a');
            if (stage == 2) runner.StartCoroutine(Knights(attacker, head.Attackers.ToArray()));
            if (stage == 3)
            {
                Actor[] targets = head.Attackers.ToArray();
                head.Attackers.Clear();
                head.Ready = Time.time + Calm + (targets.Length - 1) * (AimTime + ShotTime + NextShot);
                runner.StartCoroutine(Punish(head, targets));
            }
        }

        static void Say(Head head, string[] lines)
        {
            string line;
            do line = lines[UnityEngine.Random.Range(0, lines.Length)]; while (line == head.Said);
            head.Said = line;
            // Такого ключа в таблице фраз нет, и игра показывает сам текст, со звуком его голоса и у всех участников.
            LazySingletonBehavior<GameDirector>.Instance.StartBrazenHeadConvo(line, true, true);
        }

        static void SetMood(Head head, Actor about, char mood)
        {
            Feel(head.Actor, mood);
            Send(about, Mood, s => s.PutByte((byte)mood), Serialization.STORAGE_SPACE_BYTE);
        }

        // h спокоен, i раздражён, a злится: от этого зависят его движения. Свет глаза настроен не во всех комнатах.
        static void Feel(BrazenHeadActor head, char mood)
        {
            Animator animator = head.GetComponent<Animator>();
            if (animator != null) animator.SetInteger("AwareState", mood == 'h' ? 0 : mood == 'i' ? 1 : 2);
            if ((mood == 'h' ? Calmed : mood == 'i' ? Irritated : Angry).Get(head) != null) head.PlayHappinessEmotion(mood);
        }

        // ---- Для окна проверки

        public static void Run(IEnumerator routine) { runner.StartCoroutine(routine); }

        // Сколько до ближайшего, меньше нуля: поблизости его нет.
        public static float Distance(Actor hero)
        {
            Head head = heads.Count == 0 ? null : Nearest(hero.Position);
            return head == null || head.Wall == null ? -1f : Mathf.Sqrt(head.Wall.bounds.SqrDistance(hero.Position));
        }

        // Ответить сразу, не дожидаясь, пока он снова обратит внимание. stage: с нуля.
        public static void Provoke(Actor hero, int stage)
        {
            Head head = Nearest(hero.Position);
            if (head == null || !IsHost) return;
            head.Stage = stage;
            head.Ready = 0f;
            Attacked(head, hero);
        }

        public static void Calmly(Actor hero)
        {
            Head head = Nearest(hero.Position);
            if (head == null || !IsHost) return;
            head.Stage = 0;
            head.Ready = 0f;
            head.Attackers.Clear();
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

        static IEnumerator Knights(Actor attacker, Actor[] targets)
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
                LazySingletonBehavior<ActorManager>.Instance.Spawn(KnightId, KnightLevel, (Actor.Faction)1, places[i],
                    Quaternion.LookRotation(look), knight => runner.StartCoroutine(Enter(knight, target)));
            }
        }

        static IEnumerator Enter(Actor knight, Actor target)
        {
            float end = Time.time + 10f;
            while (knight != null && (knight.Body == null || Mind.Get(knight) == null) && Time.time < end) yield return null;
            if (knight == null || knight.Body == null) yield break;
            Vector3 place = knight.Position;
            ShowAppear(place);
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
                foreach (float angle in new[] { 0f, 40f, -40f, 80f, -80f, 120f, -120f, 160f, -160f })
                {
                    if (places.Count == KnightCount) return places;
                    Vector3 way = Quaternion.Euler(0f, angle, 0f) * forward;
                    if (Physics.SphereCast(chest, 0.5f, way, out hit, distance + 0.6f, 1 << world)) continue;
                    if (!Physics.Raycast(chest + way * distance + Vector3.up, Vector3.down, out hit, 4f, 1 << world) || hit.normal.y < 0.7f) continue;
                    Vector3 place = hit.point + Vector3.up * 0.1f;
                    if (places.Exists(p => (p - place).sqrMagnitude < 2f * 2f)) continue;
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

        // ---- Луч

        static IEnumerator Punish(Head head, Actor[] targets)
        {
            yield return new WaitForSeconds(SpeechTime);
            foreach (Actor target in targets)
            {
                if (head.Actor == null) yield break;
                if (target == null || !target.IsAlive || target.Body == null) continue;
                Send(target, Shoot, null, 0);
                runner.StartCoroutine(Beam(head.Actor, target));
                yield return new WaitForSeconds(AimTime + ShotTime + NextShot);
            }
            yield return new WaitForSeconds(2f);
            Actor about = Array.Find(targets, t => t != null);
            if (head.Actor != null && about != null) SetMood(head, about, 'h');
        }

        static IEnumerator Beam(BrazenHeadActor head, Actor target)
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
            Transform eye = Eye(head);
            if (beam != null)
            {
                Laser laser = beam.GetComponent<Laser>();
                laser.enabled = false; // сам он целится и ранит, а здесь нужен только вид
                flash = HitFlash.Get(laser);
                line = beam.GetComponentInChildren<LineRenderer>(true);
                group = beam.GetComponentInChildren<FXGroup>(true);
                beam.name = "NecroWorld beam";
                beam.transform.position = eye.position;
                beam.SetActive(true);
                if (group != null) group.Play(false);
            }
            Sound("SharedFX_play_OnLaserWarmup", Chest(target), 1.5f);
            bool struck = false;
            Vector3 aim = Chest(target);
            for (float t = 0f; t < AimTime + ShotTime; t += Time.deltaTime)
            {
                if (target != null && target.Body != null) aim = Chest(target);
                if (line != null && eye != null)
                {
                    float width = t < AimTime ? AimWidth * (1f + t / AimTime) : ShotWidth * Mathf.Clamp01((AimTime + ShotTime - t) / (ShotTime * 0.5f));
                    line.enabled = true;
                    line.SetWidth(width, width);
                    line.SetPosition(0, eye.position);
                    line.SetPosition(1, aim);
                }
                if (!struck && t >= AimTime)
                {
                    struck = true;
                    Strike(eye == null ? aim : eye.position, target, aim, flash);
                }
                yield return null;
            }
            if (group != null) group.Stop();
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

        static void Strike(Vector3 from, Actor target, Vector3 aim, GameObject flash)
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
            CameraShakeEmitter.DoShake(aim, 1f);
            // Здоровьем и падением героя распоряжается только игра его владельца.
            if (target == null || !target.IsAlive || !target.IsLocalPlayer) return;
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

        public static bool Receive(Actor __instance, SerializationStream stream)
        {
            if (stream.bytes[stream.offset] != Mark) return true;
            stream.GetByte();
            byte kind = stream.GetByte();
            if (IsHost) return false;
            Head head = Nearest(__instance.Position);
            if (kind == Mood)
            {
                char mood = (char)stream.GetByte();
                if (head != null) Feel(head.Actor, mood);
            }
            else if (kind == Appear) ShowAppear(stream.GetVector3());
            else if (kind == Shoot && head != null && __instance.Body != null) runner.StartCoroutine(Beam(head.Actor, __instance));
            return false;
        }
    }
}
