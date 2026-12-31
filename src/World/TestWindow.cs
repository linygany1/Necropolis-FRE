using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HBS;
using HBS.Net;
using Necro;
using NecroMods;
using UnityEngine;

namespace NecroWorld
{
    // Окно проверки по F4: выдать любое оружие модов, призвать врагов, запустить ответы Медноголового и так далее.
    // Пока окно открыто, герой стоит, а курсор свободен. Игра при этом идёт дальше.
    // До остальных модов окно дотягивается через отражение: их может и не быть.
    public class TestWindow : MonoBehaviour
    {
        public static KeyCode Key = KeyCode.F4;

        static readonly string[,] Staffs =
        {
            { "Синий: сбивающий луч", "StaffOfUnpronouncable" }, { "Красный: луч", "StaffOfBewilderment" },
            { "Золотой: телепорт", "StaffOfInscruitable" }, { "Призрачный: призыв", "StaffOfWTF" },
            { "Светильник", "ShadowbornBoltStaff" }, { "Светильник, второй", "ShadowbornScatterbombStaff" }
        };
        static readonly string[,] Crossbows =
        {
            { "Обычный", "MagicCrossbow" }, { "Огненный", "FireMagicCrossbow" }, { "Ледяной", "IceMagicCrossbow" },
            { "Ядовитый", "PoisonMagicCrossbow" }, { "Чародейский", "ArcaneMagicCrossbow" }, { "Споровый", "SporeMagicCrossbow" },
            { "Призрачный", "GhostMagicCrossbow" }, { "Гриневый", "GrineMagicCrossbow" },
            { "Огнемёт", "Flameburster" }, { "Мортира", "Mortar" }
        };
        static readonly string[,] NagualShields =
        {
            { "Бирюзовый: луч", "NagualBuckler" }, { "Золотой: сильный луч", "NagualSniperBuckler" },
            { "Красный: мощный луч", "NagualSpinnerBuckler" }, { "Зелёный: шар", "NagualHunterBuckler" },
            { "Фиолетовый: усиление", "NagualWailerBuckler" }
        };
        static readonly string[,] Enemies =
        {
            { "Маг с синим посохом", "ShellMageNormal" }, { "Маг с красным", "ShellMageBlaster" },
            { "Маг с золотым", "ShellMageTeleporter" }, { "Маг с призрачным", "ShellMageSummoner" },
            { "Тенерождённый-строитель", "ShadowBornBuilder" }, { "Тенерождённый-прыгун", "ShadowBornJumper" },
            { "Скелет (слабый)", "SkeletonGuard" }, { "Заводной Рыцарь", "ClockworkKnightSoldier" },
            { "Рыцарь Death's Eye", "DeathEyeClockworkKnight" }, { "Нагуаль бирюзовый", "NagualNormal" },
            { "Нагуаль золотой", "NagualSniper" }, { "Нагуаль красный", "NagualSpinner" },
            { "Нагуаль зелёный", "NagualHunter" }, { "Нагуаль фиолетовый", "NagualWailer" }
        };
        static readonly string[] Answers = { "1. Первый ответ", "2. Раздражён", "3. Три рыцаря", "4. Луч из глаза", "5. Смертельный луч", "Рыцари Death's Eye" };
        static readonly string[] Hands = { "j_r_weapon", "j_l_weapon" };

        const string Upgrade = "Restoration_Upgrade", Gem = "Gem1";
        const string Door = "pf-interactables-door_tall", Shop = "ab-chemist-shop", OldMan = "ab-dorman-store";
        const float KillRadius = 50f;
        const float Width = 1240f, Height = 710f; // в точках экрана высотой 1080

        static readonly Field<Actor, BasicCreatureAI> Mind = new Field<Actor, BasicCreatureAI>("thisAI");

        static readonly MethodInfo DropEquipment = AccessTools.Method(typeof(Inventory), "DropEquipment");

        static bool isOpen, neverDie, calmEnemies;
        readonly List<GameObject> placed = new List<GameObject>();
        static Type doors; // мод дверей или null, если он не установлен
        Action todo;
        Banner banner;
        Sheet sheet;
        GUIStyle panel, title, button, pressed, text;

        public static void Patch(Harmony harmony)
        {
            Type me = typeof(TestWindow);
            // Так игра сама освобождает курсор и перестаёт слушать управление героем.
            harmony.Patch(AccessTools.Method(typeof(Necro.UI.UIManager), "get_IsMenusActive"), null, new HarmonyMethod(me, "MenusActive"));
            harmony.Patch(AccessTools.Method(typeof(Actor), "Kill"), new HarmonyMethod(me, "BeforeKill"));
        }

        public static void MenusActive(ref bool __result) { if (isOpen) __result = true; }

        // Падение в пропасть не отменяем: игра сама возвращает героя.
        public static bool BeforeKill(Actor __instance, bool force)
        {
            if (!neverDie || !force || !__instance.IsLocalPlayer || !__instance.IsAlive) return true;
            __instance.Set(Stats.Health, __instance.Get(Stats.HealthMax));
            return false;
        }

        static Actor Hero
        {
            get
            {
                if (Game.Data == null || !ThirdPersonCameraControl.HasInstance) return null;
                Actor hero = ThirdPersonCameraControl.Instance.CharacterActor;
                return hero != null && hero.Body != null && hero.IsAlive ? hero : null;
            }
        }

        static Inventory Bag(Actor hero) { return Inventory.Get(hero.gameObject, true); }

        static bool IsHost
        {
            get { return LazySingletonBehavior<NetworkManager>.HasInstance && LazySingletonBehavior<NetworkManager>.Instance.IsSimulationServer; }
        }

        void Start()
        {
            doors = AccessTools.TypeByName("NecroDoors.Doors");
            sheet = gameObject.AddComponent<Sheet>();
            sheet.enabled = false;
            sheet.Window = this;
        }

        // Рисует окно. Отдельно, чтобы закрытое окно ничего не стоило: даже пустой OnGUI мусорит в памяти на каждом кадре.
        class Sheet : MonoBehaviour
        {
            public TestWindow Window;
            void OnGUI() { Window.Draw(); }
        }

        void Update()
        {
            if (isOpen && Hero == null) isOpen = false;
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt); // Alt+F4 закрывает игру
            if (Input.GetKeyDown(Key) && !alt)
            {
                if (Hero != null) isOpen = !isOpen;
                else Say("Окно проверки открывается, когда герой уже в игре");
            }
            if (sheet.enabled != isOpen) sheet.enabled = isOpen;
            if (todo == null) return;
            Action action = todo;
            todo = null;
            try { action(); }
            catch (Exception e) { Debug.LogError("[NecroWorld] test window: " + e); Say("Не получилось"); }
        }

        void Say(string line)
        {
            if (banner == null) banner = Banner.Create(gameObject, 0.9f);
            banner.Say(line, 3f);
        }

        // ---- Вид

        void Draw()
        {
            if (!isOpen) return;
            Actor hero = Hero;
            if (hero == null) return;
            if (panel == null) MakeStyles();
            float scale = Mathf.Min(Screen.height / 1080f, Screen.width / (Width + 40f));
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            GUILayout.BeginArea(new Rect((Screen.width / scale - Width) / 2f, (Screen.height / scale - Height) / 2f, Width, Height), panel);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Проверка модов Necropolis FRE", title);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Закрыть (" + Key + ")", button, GUILayout.Width(180f))) isOpen = false;
            GUILayout.EndHorizontal();
            GUILayout.Label("Лучше завести для проверки отдельный забег: всё выданное в нём и останется. Игра идёт и при открытом окне.", text);

            GUILayout.BeginHorizontal();
            Column(delegate { Weapons(hero); });
            Column(delegate { HeroAndRoom(hero); });
            Column(delegate { Fighters(hero); });
            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }

        static void Column(Action content)
        {
            GUILayout.BeginVertical(GUILayout.Width(Width / 3f - 14f));
            content();
            GUILayout.EndVertical();
        }

        void Weapons(Actor hero)
        {
            GUILayout.Label("Посохи (сразу в руки)", title);
            Grid(Staffs, id => Give(hero, id));
            if (Press("Перезарядить все посохи")) todo = ResetStaffs;

            GUILayout.Label("Арбалеты (сразу в руки)", title);
            Grid(Crossbows, id => Give(hero, id));
            GUILayout.BeginHorizontal();
            if (Press("Полный запас")) todo = delegate { Ammo(hero, false); };
            if (Press("Оставить по одному")) todo = delegate { Ammo(hero, true); };
            GUILayout.EndHorizontal();
            if (Press("Остудить огнемёт")) todo = CoolDown;

            GUILayout.Label("Ближний бой", title);
            GUILayout.BeginHorizontal();
            if (Press("Пустые руки")) todo = delegate { EmptyHands(hero); };
            if (Press("Простой меч")) todo = delegate { Give(hero, "BaseShortsword"); };
            GUILayout.EndHorizontal();
        }

        void HeroAndRoom(Actor hero)
        {
            Inventory bag = Bag(hero);
            GUILayout.Label("Герой", title);
            GUILayout.Label("Здоровье " + Whole(hero, Stats.Health) + " из " + Whole(hero, Stats.HealthMax) + ", запас сил " +
                Whole(hero, Stats.Stamina) + " из " + Whole(hero, Stats.StaminaMax) + "\nУлучшений " + Level(bag) + " из " + Actor.RestorationCap +
                ", гемов " + bag.GetCurrency(Gem), text);
            if (Press("Вылечить и вернуть силы")) todo = delegate { Heal(hero); };
            if (Check(neverDie, "Не умирать")) todo = delegate { neverDie = !neverDie; };
            GUILayout.BeginHorizontal();
            if (Press("Улучшение +1")) todo = delegate { UpgradeOnce(hero); };
            if (Press("Снять улучшения")) todo = delegate { StartCoroutine(RemoveUpgrades(hero)); };
            GUILayout.EndHorizontal();
            if (Press("+1000 гемов")) todo = delegate { Bag(hero).AddCurrency(Gem, 1000, false); };

            GUILayout.Label("Двери", title);
            GUILayout.Label(Waiting < 0 ? "Мод дверей не установлен: сами они не закроются" : "Открытых дверей, которые закроются сами: " + Waiting, text);
            GUILayout.BeginHorizontal();
            if (Press("Поставить дверь")) todo = delegate { Put(hero, Door, 4f); };
            if (Press("Закрыть сейчас")) todo = CloseDoors;
            GUILayout.EndHorizontal();

            GUILayout.Label("Лавка", title);
            GUILayout.BeginHorizontal();
            if (Press("Химик рядом")) todo = delegate { Put(hero, Shop, 5f); };
            if (Press("Старик рядом")) todo = delegate { Put(hero, OldMan, 4f); };
            if (Press("Вернуть Старика")) todo = ReturnOldMan;
            GUILayout.EndHorizontal();
            if (Press("Убрать поставленное (" + placed.Count + ")")) todo = RemovePlaced;

            GUILayout.Label("Щиты Нагуалей (сразу в руку)", title);
            Grid(NagualShields, id => Give(hero, id));
            if (Press("Зарядить щиты")) todo = ChargeShields;
        }

        void Fighters(Actor hero)
        {
            GUILayout.Label("Медноголовый", title);
            float far = BrazenHead.Distance(hero);
            GUILayout.Label(far < 0f ? "Рядом его нет. Он стоит в стартовой комнате и под безопасными комнатами."
                : "До него " + Mathf.RoundToInt(far) + " м. Обычные удары по нему тоже считаются, но не чаще раза в 5 секунд. Кнопки ниже действуют сразу.", text);
            GUI.enabled = far >= 0f && IsHost;
            for (int i = 0; i < Answers.Length; i += 2)
            {
                GUILayout.BeginHorizontal();
                for (int k = i; k < i + 2 && k < Answers.Length; k++)
                {
                    // Последняя кнопка: четвёртый ответ, когда его доводят до луча уже в третий раз.
                    int stage = k < 5 ? k : 2, peaks = k < 5 ? 0 : 2;
                    if (Press(Answers[k])) todo = delegate { isOpen = false; BrazenHead.Provoke(hero, stage, peaks); };
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (Press("Подойти к нему")) todo = delegate { BrazenHead.Approach(hero); };
            if (Press("+15 секунд")) todo = delegate { BrazenHead.Wait(hero); };
            if (Press("Успокоить")) todo = delegate { BrazenHead.Calmly(hero); };
            GUILayout.EndHorizontal();
            GUI.enabled = true;

            GUILayout.Label("Враги", title);
            if (!IsHost) GUILayout.Label("Призвать врагов может только хозяин игры.", text);
            GUI.enabled = IsHost;
            if (Check(calmEnemies, "Призванные стоят смирно")) todo = delegate { calmEnemies = !calmEnemies; };
            Grid(Enemies, id => Summon(hero, id));
            if (Press("Убить врагов рядом (с добычей)")) todo = delegate { KillEnemies(hero); };
            GUI.enabled = true;
        }

        void Grid(string[,] items, Action<string> act)
        {
            for (int i = 0; i < items.GetLength(0); i += 2)
            {
                GUILayout.BeginHorizontal();
                for (int k = i; k < i + 2 && k < items.GetLength(0); k++)
                {
                    string id = items[k, 1];
                    if (Press(items[k, 0])) todo = delegate { act(id); };
                }
                GUILayout.EndHorizontal();
            }
        }

        // Кнопки в ряду одинаковой ширины, какой бы ни была надпись.
        bool Press(string name) { return GUILayout.Button(name, button, GUILayout.Width(0f), GUILayout.ExpandWidth(true)); }

        bool Check(bool on, string name)
        {
            return GUILayout.Button(name + (on ? ": да" : ": нет"), on ? pressed : button, GUILayout.Width(0f), GUILayout.ExpandWidth(true));
        }

        static int Whole(Actor hero, Necro.Data.Stats.StatDef stat) { return Mathf.RoundToInt(hero.Get(stat)); }

        void MakeStyles()
        {
            panel = new GUIStyle();
            panel.normal.background = Fill(0.05f, 0.05f, 0.07f, 0.93f);
            panel.padding = new RectOffset(18, 18, 14, 14);
            title = new GUIStyle(GUI.skin.label) { fontSize = 19, fontStyle = FontStyle.Bold };
            title.normal.textColor = new Color(1f, 0.8f, 0.4f);
            title.margin = new RectOffset(4, 4, 10, 2);
            button = new GUIStyle(GUI.skin.button) { fontSize = 15, fixedHeight = 32f };
            button.border = new RectOffset();
            button.normal.background = Fill(0.42f, 0.44f, 0.52f, 1f);
            button.hover.background = Fill(0.55f, 0.57f, 0.67f, 1f);
            button.active.background = Fill(0.75f, 0.6f, 0.3f, 1f);
            pressed = new GUIStyle(button);
            pressed.normal.background = pressed.hover.background = Fill(0.65f, 0.48f, 0.15f, 1f);
            text = new GUIStyle(GUI.skin.label) { fontSize = 15, wordWrap = true };
        }

        static Texture2D Fill(float r, float g, float b, float a)
        {
            Texture2D t = new Texture2D(1, 1);
            t.SetPixel(0, 0, new Color(r, g, b, a));
            t.Apply();
            DontDestroyOnLoad(t);
            return t;
        }

        // Как будто ушедший Старик уже переждал свои пять минут.
        void ReturnOldMan()
        {
            Type man = AccessTools.TypeByName("NecroMerchant.OldMan");
            MethodInfo back = man == null ? null : AccessTools.Method(man, "Hurry");
            if (back == null) Say("Мод Старика не установлен или старый");
            else if ((int)back.Invoke(null, null) == 0) Say("Старик никуда не уходил");
        }

        // ---- Оружие

        static void Give(Actor hero, string id)
        {
            Bag(hero).AddEquipment(Game.Data.Items.Get(id).CreateItem(), true, null);
        }

        void EmptyHands(Actor hero)
        {
            if (AccessTools.TypeByName("NecroFists.Fists") == null) { Say("Мод кулаков не установлен"); return; }
            Inventory bag = Bag(hero);
            foreach (string hand in Hands)
            {
                List<Equippable> list = bag.GetEquipmentListFromBone(hand);
                if (list == null) continue;
                foreach (Equippable e in list.ToArray()) if (e != null && e.ItemDef != null) DropEquipment.Invoke(bag, new object[] { e.ItemDef });
            }
        }

        // Мод арбалетов хранит число на единицу больше, чем есть на самом деле.
        static void Ammo(Actor hero, bool last)
        {
            Inventory bag = Bag(hero);
            bag.SetAmmo("StaffMod_Bolts", last ? 2 : 61);
            bag.SetAmmo("StaffMod_BoltsLoaded", last ? 2 : 10);
            bag.SetAmmo("StaffMod_Bombs", last ? 2 : 36);
            bag.SetAmmo("StaffMod_BombsLoaded", 2);
        }

        void ResetStaffs()
        {
            Type type = AccessTools.TypeByName("NecroStaffs.StaffPowers");
            UnityEngine.Object mod = type == null ? null : FindObjectOfType(type);
            if (mod == null) { Say("Мод посохов не установлен"); return; }
            object cooldowns = AccessTools.Field(type, "cooldowns").GetValue(mod);
            AccessTools.Method(cooldowns.GetType(), "Clear").Invoke(cooldowns, null);
        }

        void ChargeShields()
        {
            Type shields = AccessTools.TypeByName("NecroShields.Shields");
            if (shields == null) { Say("Мод щитов не установлен"); return; }
            AccessTools.Method(shields, "Recharge").Invoke(null, null);
        }

        void CoolDown()
        {
            Type heat = AccessTools.TypeByName("NecroCrossbows.Heat");
            if (heat == null) { Say("Мод арбалетов не установлен"); return; }
            AccessTools.Field(heat, "units").SetValue(null, 0);
            AccessTools.Field(heat, "overheatEnd").SetValue(null, 0f);
        }

        // ---- Герой

        static void Heal(Actor hero)
        {
            hero.Set(Stats.Exhaustion, 0f);
            hero.Set(Stats.Poison, 0f);
            hero.Set(Stats.Health, hero.Get(Stats.HealthMax));
            hero.Set(Stats.Stamina, hero.Get(Stats.StaminaMax));
        }

        static int Level(Inventory bag)
        {
            Item upgrade = bag.GetUpgrade(Upgrade);
            return upgrade == null ? 0 : upgrade.intValue;
        }

        void UpgradeOnce(Actor hero)
        {
            Inventory bag = Bag(hero);
            if (Level(bag) < Actor.RestorationCap) bag.AddUpgrade(Upgrade);
            else Say("Улучшений уже столько, сколько можно");
        }

        // По одному за кадр: мод запаса сил должен успеть снять свою прибавку.
        static IEnumerator RemoveUpgrades(Actor hero)
        {
            while (hero != null && Level(Bag(hero)) > 0)
            {
                Bag(hero).RemoveUpgrade(Upgrade);
                yield return null;
                yield return null;
            }
        }

        // ---- Комната

        void CloseDoors()
        {
            if (Waiting < 0) { Say("Мод дверей не установлен"); return; }
            Say(Waiting == 0 ? "Открытых дверей нет: сначала открой обычную дверь" : "Дверь закроется, как только в проёме и рядом никого не будет");
            AccessTools.Method(doors, "CloseNow").Invoke(null, null);
        }

        // Сколько дверей ждут закрытия, меньше нуля: мода дверей нет.
        static int Waiting
        {
            get { return doors == null ? -1 : (int)AccessTools.Property(doors, "Waiting").GetValue(null, null); }
        }

        // Поставленное не принадлежит ни одной комнате, поэтому в сохранение не попадает.
        void Put(Actor hero, string prefab, float distance)
        {
            Vector3 place;
            if (!InFront(hero, distance, out place)) { Say("Вокруг мало места: выйди на свободную площадку"); return; }
            Vector3 back = hero.Position - place;
            // Ровно вдоль стен, как в самой игре: иначе мод сочтёт проём двери шире, чем он есть.
            back = Mathf.Abs(back.x) > Mathf.Abs(back.z) ? new Vector3(Mathf.Sign(back.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(back.z));
            string path = null;
            foreach (AssetManifest.Entry e in AssetManifest.Instance.Entries)
                if (e.aref != null && (e.aref == prefab || e.aref.EndsWith("/" + prefab))) path = e.aref;
            if (path == null) { Say("В игре этого нет"); return; }
            PrefabManager.LoadAsync<GameObject>(path, delegate(GameObject model)
            {
                if (model == null) { Say("Не загрузилось"); return; }
                placed.Add((GameObject)Instantiate(model, place, Quaternion.LookRotation(back)));
                Debug.Log("[NecroWorld] test window placed " + prefab + " at " + place);
            }, 0);
        }

        // Перед героем, а если там занято, то по сторонам от него.
        static bool InFront(Actor hero, float distance, out Vector3 place)
        {
            int world = 1 << LayerMask.NameToLayer("World");
            Vector3 chest = hero.Position + Vector3.up, forward = hero.Body.transform.forward;
            forward.y = 0f;
            forward.Normalize();
            place = Vector3.zero;
            RaycastHit hit;
            foreach (float angle in new[] { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 130f, -130f, 180f })
            {
                Vector3 way = Quaternion.Euler(0f, angle, 0f) * forward;
                if (Physics.SphereCast(chest, 0.6f, way, out hit, distance + 1f, world)) continue;
                if (!Physics.Raycast(chest + way * distance, Vector3.down, out hit, 3f, world) || hit.normal.y < 0.9f) continue;
                place = hit.point;
                return true;
            }
            return false;
        }

        void RemovePlaced()
        {
            foreach (GameObject g in placed) if (g != null) Destroy(g);
            placed.Clear();
        }

        // ---- Враги

        static void Summon(Actor hero, string id)
        {
            bool calm = calmEnemies;
            Vector3 place = BrazenHead.Places(hero)[0], look = hero.Position - place;
            look.y = 0f;
            LazySingletonBehavior<ActorManager>.Instance.Spawn(id, 1, (Actor.Faction)1, place, Quaternion.LookRotation(look),
                delegate(Actor enemy) { if (calm) BrazenHead.Run(Calm(enemy)); });
        }

        static IEnumerator Calm(Actor enemy)
        {
            float end = Time.time + 10f;
            while (enemy != null && (enemy.Body == null || Mind.Get(enemy) == null) && Time.time < end) yield return null;
            if (enemy != null && Mind.Get(enemy) != null) Mind.Get(enemy).enabled = false;
        }

        static void KillEnemies(Actor hero)
        {
            foreach (Actor a in new List<Actor>(LazySingletonBehavior<ActorManager>.Instance.Actors))
                if (a != null && !a.IsPlayer && a.IsAlive && (int)a.faction == 1 && (a.Position - hero.Position).magnitude < KillRadius)
                    a.Kill(true, false, null, true, false);
        }
    }
}
