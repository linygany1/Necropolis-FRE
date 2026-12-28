using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using HBS;
using Necro;
using Necro.Data.Stats;
using Necro.FX;
using UnityEngine;

namespace NecroCrossbows
{
    // Огнемёт (Flameburster): патроны бесконечные, но от выстрелов он раскаляется и на десятой единице взрывается.
    public static class Heat
    {
        public const string WeaponId = "Flameburster";
        public const int Max = 10;
        public const int HeavyShot = 4;   // столько добавляет тяжёлый выстрел, обычный добавляет 1
        const float CoolTime = 1.5f;      // столько остывает одна единица, пока герой не стреляет
        const float OverheatTime = 15f;   // столько остывает взорвавшийся огнемёт
        const float BlastRadius = 1.2f, BurnTime = 5f, BurnRate = 8f;
        const string BoltPrefab = "eq-weapon-crossbow-bolt_flameburster"; // у его снаряда берём вид взрыва

        // Этим эффектом игра нигде не пользуется, но его имя знают игры всех участников, поэтому поджог передаётся по сети.
        const string EffectId = "Wand_DoT_Low";

        static EffectDef burn;
        static GameEffectActorMethod ignite;
        static int units;
        static float cooled, overheatEnd;
        static Actor owner;
        static int frame = -1;
        static bool prepared;
        static readonly HotGlow glow = new HotGlow();

        public static bool Is(WeaponBody weapon) { return weapon != null && weapon.ItemDef != null && weapon.ItemDef.id == WeaponId; }
        public static int Units { get { return units; } }
        public static bool Overheated { get { return Time.time < overheatEnd; } }
        public static float Left { get { return Mathf.Max(0f, overheatEnd - Time.time); } }

        // Строка на экране вместо числа болтов.
        public static string Text
        {
            get
            {
                if (Overheated) return "<color=#FF5040>Перегрев: " + Mathf.CeilToInt(Left) + " с</color>";
                string n = units.ToString();
                if (units >= Max - 3) n = "<color=#FF5040>" + n + "</color>";
                else if (units > 0) n = "<color=#FFA040>" + n + "</color>";
                return "Нагрев " + n + " / " + Max;
            }
        }

        // От 0 до 1, плавно.
        public static float Level
        {
            get { return Overheated ? Left / OverheatTime : Mathf.Clamp01((units - cooled / CoolTime) / Max); }
        }

        public static void Apply(DataManager data)
        {
            burn = data.Effects.Get(EffectId);
            burn.affectedType = (EffectDef.AffectedType)0; // все, и сам стрелок
            burn.radius = BlastRadius;
            burn.worldMethod = Boom;
            ignite = GameEffectManager.CreateMethod_Buff(new StatModPair[] { new StatModPair(Stats.HealthRate, -BurnRate) },
                BurnTime, false, new string[] { "fire" });
            burn.actorMethod = Hit;
        }

        // weapon: огнемёт в руках или null; firing: идёт выстрел из него, в это время он не остывает.
        public static void Update(Actor actor, WeaponBody weapon, bool firing)
        {
            if (frame == Time.frameCount) return;
            frame = Time.frameCount;
            if (actor != owner || actor == null || !actor.IsAlive) { units = 0; cooled = 0f; overheatEnd = 0f; owner = actor; }
            if (!Overheated && units > 0 && !firing)
            {
                cooled += Time.deltaTime;
                if (cooled >= CoolTime) { cooled -= CoolTime; units--; }
            }
            if (units == 0) cooled = 0f;
            if (weapon != null && !prepared) { prepared = true; Prepare(null); }
            glow.Update(weapon, Level);
            Sizzle.Update(weapon, Level);
        }

        public static void Add(int shots, Actor actor, WeaponBody weapon, ActionDef action)
        {
            if (Overheated) return;
            units += shots;
            cooled = 0f;
            if (units < Max) return;
            units = 0;
            overheatEnd = Time.time + OverheatTime;
            GameEffectManager.ApplyEffects(new EffectDef[] { burn }, actor, weapon, action, null, actor.Position);
            CameraShakeEmitter.DoShake(actor.Position, 0.8f);
            Debug.Log("[NecroCrossbows] flameburster overheated");
        }

        static readonly MethodInfo Knockdown = typeof(Actor).GetMethod("NotifyWeaponKnockdown",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        // Горят все, кто рядом, а с ног взрыв сбивает только игроков. В сети каждый роняет своего героя сам,
        // движение остальным передаёт игра.
        static void Hit(EffectContext context, Actor target)
        {
            ignite(context, target);
            if (!target.IsAlive || !target.IsPlayer || target.IsRemotePlayer || target.IsKnockdown) return;
            // Стрелок падает назад, остальные от взрыва.
            Vector3 push = target == context.sourceActor ? -target.Body.transform.forward : target.Position - context.sourcePoint;
            push.y = 0f;
            Knockdown.Invoke(target, new object[] { push.normalized * 10f });
        }

        static FXBank blast;
        static bool loading;

        // Берём взрыв у снаряда огнемёта. Загружается не сразу, поэтому готовим заранее, как только огнемёт взяли в руки.
        static void Prepare(Action then)
        {
            if (blast != null) { if (then != null) then(); return; }
            if (loading && then == null) return;
            loading = true;
            PrefabManager.InstantiatePrefab(BoltPrefab, false, null, Vector3.zero, Quaternion.identity, delegate(GameObject bolt)
            {
                loading = false;
                FXBank source = bolt == null ? null : bolt.GetComponentInChildren<FXBank>(true);
                FXPayload payload = source == null ? null : source.GetPayload("aoe");
                if (bolt != null) UnityEngine.Object.Destroy(bolt);
                if (payload == null) { Debug.LogError("[NecroCrossbows] no blast effect"); return; }
                if (blast == null)
                {
                    GameObject host = new GameObject("NecroCrossbows blast");
                    UnityEngine.Object.DontDestroyOnLoad(host);
                    blast = host.AddComponent<FXBank>();
                    blast.payloadFX = new List<FXPayload> { payload };
                }
                if (then != null) then();
            });
        }

        // Вид и звук взрыва. Выполняется в игре каждого участника, у которого есть мод.
        static void Boom(EffectContext context)
        {
            Vector3 at = context.sourcePoint + Vector3.up;
            Prepare(delegate
            {
                blast.transform.position = at;
                FXBank.TriggerInChildren(blast.gameObject, new string[] { "aoe" }, BlastRadius, 1f);
            });
        }
    }

    // Раскалённый огнемёт: металл рыжеет, угли внутри ярче, вокруг тёплый свет.
    public class HotGlow
    {
        static readonly Color Metal = new Color(12f, 2.6f, 0.3f, 1f);
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly FieldInfo LightIntensity = typeof(NecroLight).GetField("m_Intensity", Any);
        static readonly FieldInfo LightRange = typeof(NecroLight).GetField("m_Range", Any);
        const float HotIntensity = 0.4f, HotRange = 3f;

        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<Color> embers = new List<Color>();
        NecroLight light;
        float intensity, range, shown;
        WeaponBody held;

        public void Update(WeaponBody weapon, float level)
        {
            if (weapon != held || (weapon == null && (object)held != null))
            {
                if (held != null) Set(0f); // убранный огнемёт выглядит как обычный
                renderers.Clear(); embers.Clear(); light = null; shown = 0f;
                held = weapon;
                if (weapon == null) return;
                foreach (SkinnedMeshRenderer r in weapon.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (r.sharedMaterial == null || !r.sharedMaterial.HasProperty("_EmissionColor")) continue;
                    renderers.Add(r);
                    embers.Add(r.sharedMaterial.GetColor("_EmissionColor"));
                }
                light = weapon.GetComponentInChildren<NecroLight>(true);
                if (light != null) { intensity = (float)LightIntensity.GetValue(light); range = (float)LightRange.GetValue(light); }
            }
            if (weapon == null) return;
            // Не прыжком, а за долю секунды.
            float next = Mathf.MoveTowards(shown, level, Time.deltaTime * 1.5f);
            if (next == shown) return;
            shown = next;
            Set(shown);
        }

        void Set(float k)
        {
            for (int i = 0; i < renderers.Count; i++)
            {
                if (renderers[i] == null) continue;
                renderers[i].GetPropertyBlock(block);
                block.SetColor("_Color", Color.Lerp(Color.white, Metal, k));
                block.SetColor("_EmissionColor", embers[i] * (1f + 0.6f * k));
                renderers[i].SetPropertyBlock(block);
            }
            if (light == null) return;
            LightIntensity.SetValue(light, Mathf.Lerp(intensity, HotIntensity, k));
            LightRange.SetValue(light, Mathf.Lerp(range, HotRange, k));
            light.GetComponent<MeshFilter>().sharedMesh = light.GetMesh();
            light.UpdateShaderParams();
        }
    }

    // Шипение раскалённого ствола. Это пар Девара из звуков самой игры: берём запись из файла игры
    // и загружаем отдельным маленьким банком, чтобы она звучала и там, где Девара нет.
    public static class Sizzle
    {
        const uint BankId = 0x5AF0B0A8, EventId = 0x5AF02001, ActionId = 0x5AF02002, SoundId = 0x5AF02003;
        const uint MediaId = 862453856;       // Devar_Steam
        const uint PlayerBus = 1069431850;    // громкость звуков игрока
        const float From = 0.15f;             // тише этого нагрева не слышно
        const float Loudest = 1.3f;

        static GameObject emitter;
        static uint playing;
        static bool failed;

        public static void Update(WeaponBody weapon, float level)
        {
            if (weapon == null || level < From) { Stop(); return; }
            if (failed) return;
            if (emitter == null)
            {
                emitter = new GameObject("NecroCrossbows sizzle");
                UnityEngine.Object.DontDestroyOnLoad(emitter);
                emitter.AddComponent<AkGameObj>();
            }
            emitter.transform.position = weapon.transform.position;
            AkSoundEngine.SetGameObjectOutputBusVolume(emitter, Loudest * Mathf.InverseLerp(From * 0.7f, 1f, level));
            if (playing != 0) return;
            playing = AkSoundEngine.PostEvent(EventId, emitter);
            if (playing != 0) return;
            try { Load(); }
            catch (Exception e) { failed = true; Debug.LogError("[NecroCrossbows] sizzle: " + e); return; }
            playing = AkSoundEngine.PostEvent(EventId, emitter);
            if (playing == 0) { failed = true; Debug.LogError("[NecroCrossbows] sizzle sound failed"); }
        }

        static void Stop()
        {
            if (playing == 0) return;
            AkSoundEngine.StopPlayingID(playing, 400);
            playing = 0;
        }

        static void Load()
        {
            byte[] media = ReadMedia(Path.Combine(Application.streamingAssetsPath, "Audio/GeneratedSoundBanks/Windows/Devar.bnk"));
            var hirc = new List<byte>();
            // Звук: повторяется без конца, без положения в пространстве.
            var s = new List<byte>();
            Int(s, SoundId); Int(s, 0x00040001); s.Add(0); Int(s, MediaId); Int(s, (uint)media.Length); s.Add(0);
            s.Add(0); s.Add(0); s.Add(0); Int(s, PlayerBus); Int(s, 0); s.Add(0);
            s.AddRange(new byte[] { 1, 0x3A, 0, 0, 0, 0 });
            s.AddRange(SoundTail);
            hirc.Add(2); Int(hirc, (uint)s.Count); hirc.AddRange(s);
            hirc.Add(3); Int(hirc, 18); Int(hirc, ActionId); hirc.Add(3); hirc.Add(4); Int(hirc, SoundId);
            hirc.Add(0); hirc.Add(0); hirc.Add(0); hirc.Add(4); Int(hirc, BankId);
            hirc.Add(4); Int(hirc, 12); Int(hirc, EventId); Int(hirc, 1); Int(hirc, ActionId);

            var b = new List<byte>();
            Tag(b, "BKHD"); Int(b, 28);
            Int(b, 113); Int(b, BankId); Int(b, 0); Int(b, 1); Int(b, 0x66C); Int(b, 0); Int(b, 0);
            Tag(b, "DIDX"); Int(b, 12); Int(b, MediaId); Int(b, 0); Int(b, (uint)media.Length);
            Tag(b, "DATA"); Int(b, (uint)media.Length); b.AddRange(media);
            Tag(b, "HIRC"); Int(b, (uint)hirc.Count + 4); Int(b, 3); b.AddRange(hirc);
            byte[] bank = b.ToArray();
            // Wwise читает банк прямо из этой памяти, поэтому она не освобождается; адрес кратен 16.
            IntPtr raw = Marshal.AllocHGlobal(bank.Length + 16);
            IntPtr aligned = new IntPtr((raw.ToInt64() + 15) & ~15L);
            Marshal.Copy(bank, 0, aligned, bank.Length);
            uint id;
            Debug.Log("[NecroCrossbows] sizzle bank: " + AkSoundEngine.LoadBank(aligned, (uint)bank.Length, out id));
        }

        // Остальные настройки звука, как у самого Devar_Steam: всё по умолчанию.
        static readonly byte[] SoundTail = { 0, 0xC0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

        static byte[] ReadMedia(string path)
        {
            using (var r = new BinaryReader(File.OpenRead(path)))
            {
                uint offset = 0, size = 0;
                while (r.BaseStream.Position < r.BaseStream.Length)
                {
                    string tag = new string(r.ReadChars(4));
                    uint length = r.ReadUInt32();
                    long start = r.BaseStream.Position;
                    if (tag == "DIDX")
                        for (uint i = 0; i < length / 12; i++)
                        {
                            uint id = r.ReadUInt32(), o = r.ReadUInt32(), n = r.ReadUInt32();
                            if (id == MediaId) { offset = o; size = n; }
                        }
                    if (tag == "DATA" && size > 0)
                    {
                        r.BaseStream.Position = start + offset;
                        return r.ReadBytes((int)size);
                    }
                    r.BaseStream.Position = start + length;
                }
            }
            throw new Exception("no media in " + path);
        }

        static void Tag(List<byte> b, string s) { foreach (char c in s) b.Add((byte)c); }
        static void Int(List<byte> b, uint v) { b.AddRange(BitConverter.GetBytes(v)); }
    }
}
