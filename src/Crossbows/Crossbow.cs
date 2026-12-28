using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using HBS;
using InControl;
using Necro;
using Necro.UI;
using UnityEngine;
using UnityEngine.UI;

namespace NecroCrossbows
{
    // Запас болтов: 60 на героя, из них 9 в арбалете. Общий для всех арбалетов, хранится в сохранении игры.
    // У мортиры свой запас: 35 бомб, перезарядка после каждой, тяжёлого выстрела нет.
    // Огнемёт болтов не тратит, у него нагрев (Heat.cs).
    // Мушкетон (Blunderbuss) и Gauntlet мод не трогает: у них другой набор движений.
    public static class Crossbow
    {
        const string Currency = "Gem1";
        const string MoveSetName = "ms-weapon-crossbow";
        const string Bone = "j_l_weapon";
        const float ReloadFrom = 0.42f; // тяжёлый выстрел: отсюда начинается перезарядка
        const float ReloadDone = 0.8f;  // болты уже в арбалете
        const float SlowTime = 0.5f;    // на столько секунд дольше перезарядка после тяжёлого выстрела
        const float SlowFrom = 0.52f;   // замедляется эта часть движения, она идёт сразу после звука перезарядки
        const float SlowTo = 0.8f;
        const int FanBolts = 3;         // тяжёлый выстрел: столько болтов веером
        const float FanAngle = 10f;     // градусов между соседними болтами
        const float FanDamage = 0.75f;  // урон каждого болта в веере

        class Ammo
        {
            public string Name, TotalKey, LoadedKey;
            public int Max, Magazine, Price;
            public InputControlType BuyKey;     // кнопка в лавке
            public string ButtonText;
            public bool BuyPressed;
        }

        // В сохранении нет места для «ноль болтов», поэтому хранится число на единицу больше.
        // Нет записи: герой новый или из старого сохранения, запас полный.
        static readonly Ammo Bolts = new Ammo { Name = "Болты", TotalKey = "StaffMod_Bolts", LoadedKey = "StaffMod_BoltsLoaded",
            Max = 60, Magazine = 9, Price = 10, BuyKey = InputControlType.Action3 };
        static readonly Ammo Bombs = new Ammo { Name = "Бомбы", TotalKey = "StaffMod_Bombs", LoadedKey = "StaffMod_BombsLoaded",
            Max = 35, Magazine = 1, Price = 20, BuyKey = InputControlType.Action4 };
        static readonly Ammo[] AllAmmo = { Bolts, Bombs };
        static Ammo ammo = Bolts; // чем стреляет оружие в руках

        static readonly HashSet<string> Shops = new HashSet<string> { "DevarNormal", "OldManNormal", "Chemist" };

        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly FieldInfo Triggered = typeof(WeaponBody).GetField("hasTriggeredGameEffect", Private);
        static readonly FieldInfo StoreData = typeof(ItemMenuController).GetField("storeData", Private);
        static readonly FieldInfo CurShop = typeof(StoreMenuData).GetField("curShop", Private);
        static readonly FieldInfo ActiveButtons = typeof(ItemMenuLayout).GetField("activeButtons", Private);
        static readonly FieldInfo ItemName = typeof(PlayerWidget).GetField("activeItemText", Private);

        public static Action<string> Say = delegate { };

        static readonly FieldInfo LaunchedAt = typeof(Projectile).GetField("setTrajectoryTime", Private);
        static readonly MethodInfo SetVelocity = typeof(Projectile).GetProperty("launchVelocity").GetSetMethod(true);
        static readonly MethodInfo SendTrajectory = typeof(Projectile).GetMethod("NetworkSendTrajectory", Private);

        class Shot
        {
            public ActionDef Def;
            public float Stamina;
            public float Exhaustion;
            public bool Heavy;
            public ActionDef Light;  // обычный выстрел того же героя
            public string[] After;   // после каких движений его можно начать, как в игре
        }

        static readonly List<Shot> shots = new List<Shot>();
        static bool armed = true;      // следующий выстрел настоящий
        static bool wasFired;
        static bool wantReload;
        static float reloadStarted = -1f;
        static bool toldEmpty;
        static WeaponBody current;
        static Shot last;
        static bool wantSound;         // перезарядка началась с середины движения, её звук ещё не сыгран

        public static void Apply(DataManager data)
        {
            foreach (string id in data.ActionDefs.Keys)
            {
                ActionDef a = data.ActionDefs.Get(id);
                if (a == null || !a.ContainsMoveSet(MoveSetName)) continue;
                if (a.group != "Thief" && a.group != "Brute" && a.group != "Arcanist") continue; // только герои
                shots.Add(new Shot { Def = a, Stamina = a.staminaCostAdj, Exhaustion = a.exhaustion,
                    Heavy = a.intentType == ActionDef.IntentType.I4, After = a.preconditionLabels });
            }
            foreach (Shot heavy in shots)
                foreach (Shot light in shots)
                    if (heavy.Heavy && !light.Heavy && light.Def.group == heavy.Def.group) heavy.Light = light.Def;
            Heat.Apply(data);
            Debug.Log("[NecroCrossbows] crossbow ammo " + Bolts.Magazine + "/" + Bolts.Max + ", bombs " + Bombs.Max + ", shots " + shots.Count);
        }

        public static int Total(Inventory inv) { return Total(inv, ammo); }
        public static int Loaded(Inventory inv) { return Mathf.Min(Read(inv, ammo.LoadedKey, ammo.Magazine), Total(inv)); }
        static int Total(Inventory inv, Ammo a) { return Read(inv, a.TotalKey, a.Max); }

        static int Read(Inventory inv, string key, int full)
        {
            int n = inv.GetAmmo(key);
            return n == 0 ? full : Mathf.Clamp(n - 1, 0, full);
        }

        static void Write(Inventory inv, int total, int loaded) { Write(inv, ammo, total, loaded); }

        static void Write(Inventory inv, Ammo a, int total, int loaded)
        {
            inv.SetAmmo(a.TotalKey, total + 1);
            inv.SetAmmo(a.LoadedKey, loaded + 1);
        }

        // Вызывается и в Update, и в LateUpdate: выстрел происходит между ними.
        public static void Update()
        {
            if (shots.Count == 0) return;
            Actor actor = null;
            Inventory inv = null;
            WeaponBody weapon = null;
            if (ThirdPersonCameraControl.HasInstance)
            {
                actor = ThirdPersonCameraControl.Instance.CharacterActor;
                inv = ThirdPersonCameraControl.Instance.Inventory;
            }
            if (actor != null && inv != null)
            {
                weapon = inv.GetActiveEquippedFromBone(Bone, true) as WeaponBody;
                if (weapon != null && (weapon.ItemDef == null || weapon.ItemDef.moveSet != MoveSetName)) weapon = null;
            }
            bool hot = Heat.Is(weapon); // огнемёт: вместо болтов нагрев
            bool mortar = IsMortar(weapon);
            ammo = mortar ? Bombs : Bolts;
            UpdateCounter(weapon == null || !actor.IsAlive ? null : inv, hot);
            UpdateShop(inv);
            UpdateSlow();
            if (!hot) Heat.Update(actor, null, false);
            if (weapon == null) { current = null; wantReload = false; wantSound = false; Mute(actor, false); Block(false, false); return; }

            bool fired = (bool)Triggered.GetValue(weapon);
            if (weapon != current) { current = weapon; wasFired = fired; wantReload = false; }
            Shot shot = actor.IsAlive && actor.IsAttacking ? Find(actor.CurrentAction) : null;
            if (hot) { Block(false, false); UpdateHot(actor, weapon, shot, fired); return; }
            if (fired && !wasFired && armed)
            {
                int loaded = Loaded(inv);
                int spent = Mathf.Min(shot != null && shot.Heavy && !mortar ? FanBolts : 1, loaded);
                fanned = spent > 1;
                if (spent > 1) Fan(actor, weapon, shot.Def, spent);
                loaded -= spent;
                int left = Mathf.Max(0, Total(inv) - spent);
                Write(inv, left, loaded);
                if (loaded == 0 && left > 0) wantReload = true;
            }
            wasFired = fired;
            Spread(weapon);
            SetArmed(Loaded(inv) > 0);
            // У мортиры тяжёлого выстрела нет. А пока идёт перезарядка, частые нажатия не должны её сбивать.
            Block(mortar, Loaded(inv) == 0 && Total(inv) > 0
                && (wantReload || shot != null && shot.Heavy || Time.time < reloadStarted + 0.3f));
            foreach (Shot s in shots) // каждый болт веера бьёт как обычный выстрел
                if (s.Heavy && s.Light != null) s.Def.attackMod = s.Light.attackMod;
            if (shot != null) last = shot;
            // Выстрела нет, значит и звука его быть не должно. На перезарядку это не распространяется.
            Mute(actor, shot != null && !armed && !fired && (!shot.Heavy || Total(inv) == 0)
                || muted && shot != null && !armed);
            if (shot == null) wantSound = false;
            if (shot != null) Attacking(actor, inv, shot, fired);
            else if (wantReload && CanReload(actor)) Reload(actor, inv);
        }

        static bool hotShot; // последний выстрел огнемёта был настоящим, а не вхолостую

        static void UpdateHot(Actor actor, WeaponBody weapon, Shot shot, bool fired)
        {
            wantReload = false;
            wantSound = false;
            if (fired && !wasFired)
            {
                hotShot = armed;
                if (armed)
                {
                    int count = shot != null && shot.Heavy ? FanBolts : 1;
                    fanned = count > 1;
                    if (count > 1) Fan(actor, weapon, shot.Def, count);
                    Heat.Add(count > 1 ? Heat.HeavyShot : 1, actor, weapon, shot != null ? shot.Def : null);
                }
                else Say("Огнемёт перегрет: остынет через " + Mathf.CeilToInt(Heat.Left) + " с");
            }
            wasFired = fired;
            Heat.Update(actor, weapon, shot != null);
            Spread(weapon);
            SetArmed(!Heat.Overheated);
            foreach (Shot s in shots)
                if (s.Heavy && s.Light != null) s.Def.attackMod = s.Light.attackMod;
            if (shot != null) last = shot;
            Mute(actor, shot != null && !armed && !fired || muted && shot != null && !armed);
            if (shot == null || !shot.Heavy || !fired || !hotShot) return;
            if (actor.thisAnimator.IsInTransition(0) || !actor.thisAnimator.GetCurrentClipName(0).Contains("crossbow")) return;
            float t = actor.thisAnimator.GetCurrentStateNormalizedTime(0);
            if (t >= SlowFrom && t < SlowTo) Slow(actor);
        }

        static readonly string[] Never = { "StaffMod_never" };

        // Игра не даёт выбрать движение, пока не было того, после которого оно разрешено. Перезарядку мод запускает сам,
        // мимо этой проверки.
        static void Block(bool heavy, bool light)
        {
            foreach (Shot s in shots) s.Def.preconditionLabels = (s.Heavy ? heavy : light) ? Never : s.After;
        }

        public static bool IsMortar(WeaponBody weapon) { return weapon != null && weapon.ItemDef.id == "Mortar"; }

        static Shot Find(ActionDef def)
        {
            if (def != null)
                foreach (Shot s in shots)
                    if (s.Def == def) return s;
            return null;
        }

        // Пустой арбалет: анимация та же, но болт не вылетает и силы не тратятся.
        static void SetArmed(bool value)
        {
            armed = value;
            foreach (Shot s in shots)
            {
                s.Def.ignoreWeaponTriggerEffects = !value;
                s.Def.staminaCostAdj = value ? s.Stamina : -1f;
                s.Def.exhaustion = value ? s.Exhaustion : 0f;
            }
        }

        static bool fanned = true; // последний тяжёлый выстрел был веером, а не одним последним болтом

        // Стоит перед игровым Actor.ApplyHitDamage. Движения героев у врагов не встречаются, поэтому их урон прежний.
        public static void ScaleDamage(EffectContext context, ref float damageScale)
        {
            if (context == null || context.sourceAction == null) return;
            Shot shot = Find(context.sourceAction);
            if (shot == null || !shot.Heavy) return;
            Actor own = ThirdPersonCameraControl.HasInstance ? ThirdPersonCameraControl.Instance.CharacterActor : null;
            if (context.sourceActor == own && !fanned) return;
            damageScale *= FanDamage;
        }

        // Обычный выстрел уже выпустил один болт, добавляем остальные и разводим их в стороны.
        static readonly List<Projectile> fan = new List<Projectile>();
        static int fanSize;
        static float fanTime;

        static void Fan(Actor actor, WeaponBody weapon, ActionDef action, int count)
        {
            fan.Clear();
            fanSize = count;
            fanTime = Time.time;
            Vector3 at = weapon.transform.position;
            for (int i = 1; i < count; i++)
                GameEffectManager.ApplyEffects(weapon.ItemDef.triggerEffects, actor, weapon, action, null, at, at, false);
        }

        static void Spread(WeaponBody weapon)
        {
            if (fan.Count >= fanSize || Time.time > fanTime + 0.5f) return;
            foreach (Projectile p in UnityEngine.Object.FindObjectsOfType<Projectile>())
            {
                if (fan.Count >= fanSize) break;
                if (p.sourceWeapon != weapon || !p.Launched || fan.Contains(p)) continue;
                if ((float)LaunchedAt.GetValue(p) < fanTime - 0.2f) continue; // болт прошлого выстрела
                fan.Add(p);
                if (fan.Count == 1) continue; // первый летит точно в цель
                Quaternion turn = Quaternion.AngleAxis(fan.Count == 2 ? -FanAngle : FanAngle, Vector3.up);
                Vector3 old = p.launchVelocity;
                Vector3 now = turn * old;
                p.GetComponent<Rigidbody>().AddForce(now - old, ForceMode.VelocityChange);
                p.transform.rotation = turn * p.transform.rotation;
                SetVelocity.Invoke(p, new object[] { now });
                SendTrajectory.Invoke(p, new object[] { now, p.transform.rotation }); // остальным игрокам
            }
        }

        // Своя игровая черта «без звуков атаки»: предметы её не дают, поэтому снимать можно всегда.
        static bool muted;

        static void Mute(Actor actor, bool value)
        {
            muted = value;
            if (actor != null && actor.HasTrait(Stats.MuteAttackSounds) != value) actor.Set(Stats.MuteAttackSounds, value ? 1f : 0f);
        }

        static void Attacking(Actor actor, Inventory inv, Shot shot, bool fired)
        {
            int total = Total(inv);
            if (total == 0)
            {
                if (!fired) toldEmpty = false;
                else if (!toldEmpty) { toldEmpty = true; Say(ammo.Name + " кончились: купи у Девара, Старика или Химика"); }
                return;
            }
            if (!shot.Heavy) { if (!armed) wantReload = true; return; }
            if (actor.thisAnimator.IsInTransition(0) || !actor.thisAnimator.GetCurrentClipName(0).Contains("crossbow")) return;
            float t = actor.thisAnimator.GetCurrentStateNormalizedTime(0);
            if (!armed && !fired && t < ReloadFrom)
            {
                Animator a = actor.thisAnimator.GameObject.GetComponent<Animator>();
                if (a != null) a.Play(actor.thisAnimator.GetCurrentState(0), 0, ReloadFrom);
                wantSound = true;
            }
            if (fired && t >= SlowFrom && t < SlowTo) Slow(actor);
            if (wantSound && t >= ReloadSound.At(shot.Def, current) && t < 1f)
            {
                wantSound = false;
                ReloadSound.Play(actor, shot.Def, current);
            }
            if (t >= ReloadDone && t < 1f)
            {
                wantReload = false;
                int loaded = Mathf.Min(ammo.Magazine, total);
                if (Loaded(inv) != loaded) Write(inv, total, loaded);
            }
        }

        // Замедляем движение через игру, а не напрямую: так его увидят и остальные игроки.
        static Actor slowActor;
        static float slowSpeed, slowUntil;

        static void Slow(Actor actor)
        {
            if (slowActor != null) return;
            Animator a = actor.thisAnimator.GameObject.GetComponent<Animator>();
            float speed = actor.thisAnimator.Speed;
            if (a == null || speed <= 0f) return;
            AnimatorClipInfo[] clips = a.GetCurrentAnimatorClipInfo(0);
            if (clips.Length == 0) return;
            float part = (SlowTo - SlowFrom) * clips[0].clip.length / speed;
            slowActor = actor;
            slowSpeed = speed * part / (part + SlowTime);
            slowUntil = 0f;
            actor.thisAnimator.SetSpeed(slowSpeed, true);
        }

        // Возвращаем обычную скорость, когда перезарядка кончилась или её прервали: ударом, рывком, сменой оружия.
        static void UpdateSlow()
        {
            if (slowActor == null) { slowActor = null; return; }
            if (slowActor.thisAnimator == null) { slowActor = null; return; }
            Shot shot = slowActor.IsAlive && slowActor.IsAttacking ? Find(slowActor.CurrentAction) : null;
            if (slowUntil == 0f)
            {
                if (shot != null && shot.Heavy && !slowActor.thisAnimator.IsInTransition(0)
                    && slowActor.thisAnimator.GetCurrentStateNormalizedTime(0) < SlowTo) return;
                slowUntil = Time.time + 0.5f;
                slowActor.RefreshSpeed();
                return;
            }
            // Игра на миг останавливает движение при ударе и потом возвращает прежнюю скорость, то есть нашу.
            if (slowActor.thisAnimator.Speed == slowSpeed) slowActor.RefreshSpeed();
            if (Time.time > slowUntil) slowActor = null;
        }

        static bool CanReload(Actor actor)
        {
            return actor.IsAlive && actor.IsMovingOrIdle && !actor.IsAnimLock && !actor.IsInteracting && !actor.IsUsingItem && !MenuOpen;
        }

        static void Reload(Actor actor, Inventory inv)
        {
            wantReload = false; // прервали перезарядку: начнётся снова при следующей попытке выстрелить
            if (Total(inv) == 0 || Loaded(inv) > 0) return;
            // У ледяного, ядовитого и других особых арбалетов своя пауза между выстрелами, и игра в это время
            // не даёт выбрать тяжёлый выстрел. Перезарядке она не мешает, поэтому берём движение сами.
            foreach (Shot s in shots)
                if (last != null && s.Heavy && s.Def.group == last.Def.group) { reloadStarted = Time.time; actor.PlayAction(s.Def); return; }
        }

        static bool MenuOpen
        {
            get { return SceneSingletonBehavior<ItemMenuController>.HasInstance && ItemMenuController.IsShowing; }
        }

        // Число болтов под названием предмета быстрого доступа.
        static Text label;
        static string labelText;

        static void UpdateCounter(Inventory inv, bool hot)
        {
            if (inv == null || !MainHUD.HasInstance || MainHUD.Instance.playerWidget == null)
            {
                if (label != null) label.gameObject.SetActive(false);
                labelText = null;
                return;
            }
            if (label == null)
            {
                Text source = ItemName.GetValue(MainHUD.Instance.playerWidget) as Text;
                if (source == null) return;
                label = UnityEngine.Object.Instantiate(source);
                label.name = "NecroCrossbows bolts";
                label.transform.SetParent(source.transform.parent, false);
                foreach (LocalizedText l in label.GetComponentsInChildren<LocalizedText>(true)) UnityEngine.Object.Destroy(l);
                label.horizontalOverflow = HorizontalWrapMode.Overflow;
                label.verticalOverflow = VerticalWrapMode.Overflow;
                label.supportRichText = true;
                label.alignment = TextAnchor.UpperLeft;
                label.color = Color.white; // у образца цвет меняется: название гаснет через пару секунд
                label.rectTransform.anchoredPosition = source.rectTransform.anchoredPosition + Vector2.down * source.fontSize * 1.3f;
                labelText = null;
            }
            int loaded = Loaded(inv);
            string text = hot ? Heat.Text
                : ammo.Name + " " + (loaded == 0 ? "<color=#FF5040>0</color>" : loaded.ToString()) + " / " + (Total(inv) - loaded);
            if (text == labelText) return;
            labelText = text;
            label.text = text;
            label.gameObject.SetActive(true);
        }

        // Кнопки в лавке: одним нажатием до полного запаса, а если гемов мало, то на сколько хватит.
        static int pressFrame = -1;
        static float openedAt = -1f; // нажатие, которым открыли лавку, не должно ничего купить

        static void UpdateShop(Inventory inv)
        {
            Shop shop = null;
            if (inv != null && MenuOpen && ItemMenuController.Instance.CurrentMenu == ItemMenuController.InGameMenus.STORE)
                shop = CurShop.GetValue(StoreData.GetValue(ItemMenuController.Instance)) as Shop;
            bool sells = shop != null && shop.Def != null && Shops.Contains(shop.Def.id);
            if (!sells)
            {
                foreach (Ammo a in AllAmmo) { a.BuyPressed = false; a.ButtonText = null; }
                openedAt = -1f;
                return;
            }
            if (openedAt < 0f) openedAt = Time.realtimeSinceStartup;
            // Сначала покупки, потом кнопки: иначе после покупки они меняются местами.
            foreach (Ammo a in AllAmmo) Buy(inv, a);
            foreach (Ammo a in AllAmmo) UpdateButton(inv, a);
        }

        // Сколько штук не хватает до полного запаса и на сколько хватит гемов.
        static int Affordable(Inventory inv, Ammo a, out int price)
        {
            int count = a.Max - Total(inv, a);
            while (count > 0 && inv.GetAdjustedStoreCost(Currency, count * a.Price) > inv.GetCurrency(Currency)) count--;
            price = count > 0 ? inv.GetAdjustedStoreCost(Currency, count * a.Price) : 0;
            return count;
        }

        static void Buy(Inventory inv, Ammo a)
        {
            InputDevice device = LazySingletonBehavior<UIManager>.Instance.ActiveDevice;
            bool key = device != null && device.GetControl(a.BuyKey).WasPressed && pressFrame != Time.frameCount
                && Time.realtimeSinceStartup > openedAt + 0.3f;
            if (!a.BuyPressed && !key) return;
            a.BuyPressed = false;
            pressFrame = Time.frameCount;
            int price;
            int count = Affordable(inv, a, out price);
            if (count > 0)
            {
                inv.RemoveCurrency(Currency, price);
                int total = Total(inv, a) + count;
                Write(inv, a, total, Mathf.Min(a.Magazine, total));
                Debug.Log("[NecroCrossbows] " + a.TotalKey + " bought " + count + " for " + price);
                AudioBankManager.Instance.audioUISelect.PostEvent();
                ItemMenuController.Instance.RefreshActiveMenu();
            }
            else AudioBankManager.Instance.audioUIDeny.PostEvent();
        }

        static void UpdateButton(Inventory inv, Ammo a)
        {
            int price;
            int count = Affordable(inv, a, out price);
            string text = Total(inv, a) == a.Max ? a.Name + " полные (" + a.Max + ")"
                : count == 0 ? a.Name + ": нужно " + inv.GetAdjustedStoreCost(Currency, a.Price) + " гемов"
                : a.Name + " +" + count + " за " + price + " гемов";
            ItemMenuLayout layout = ItemMenuController.Instance.SharedLayout;
            var buttons = (Dictionary<InputControlType, ButtonTextLayout>)ActiveButtons.GetValue(layout);
            if (text == a.ButtonText && buttons.ContainsKey(a.BuyKey)) return;
            a.ButtonText = text;
            layout.AddButton(a.BuyKey, text, delegate { a.BuyPressed = true; },
                count > 0 ? ButtonTextLayout.ButtonState.ACTIVE : ButtonTextLayout.ButtonState.INACTIVE);
        }
    }

    // В игре звук перезарядки это часть звука тяжёлого выстрела, отдельно его не вызвать.
    // Поэтому загружаем крошечный банк Wwise: в нём только команды «сыграть этот звук», сами звуки лежат в банках героев.
    public static class ReloadSound
    {
        const uint BankId = 0x5AF0B0A7;
        const uint FirstId = 0x5AF01000;
        const uint BruteBank = 0x2344338B, ThiefBank = 0x46807A4F;
        static readonly uint[] BruteBow = { 1014636182 };
        static readonly uint[] ThiefBow = { 913570668 };
        static readonly uint[] BruteMortar = { 177807470, 302988241, 470372158, 525413246, 728840930 };
        static readonly uint[] ThiefMortar = { 181744989, 291074393, 809116387, 960091751, 984070133 };

        static bool loaded;

        // Момент движения, в который этот звук слышен после обычного тяжёлого выстрела.
        public static float At(ActionDef def, WeaponBody weapon)
        {
            return def.group == "Brute" ? (Crossbow.IsMortar(weapon) ? 0.57f : 0.49f) : 0.51f;
        }

        public static void Play(Actor actor, ActionDef def, WeaponBody weapon)
        {
            if (actor.Body == null) return;
            bool brute = def.group == "Brute";
            uint[] list = Crossbow.IsMortar(weapon) ? (brute ? BruteMortar : ThiefMortar) : (brute ? BruteBow : ThiefBow);
            uint id = FirstId + list[UnityEngine.Random.Range(0, list.Length)];
            if (!loaded) Load();
            if (AkSoundEngine.PostEvent(id, actor.Body.gameObject) != 0) return;
            Load(); // игра могла выгрузить банки
            if (AkSoundEngine.PostEvent(id, actor.Body.gameObject) == 0) Debug.Log("[NecroCrossbows] reload sound failed");
        }

        static void Load()
        {
            loaded = true;
            byte[] bank = Build();
            // Wwise читает банк прямо из этой памяти, поэтому она не освобождается; адрес кратен 16.
            IntPtr raw = Marshal.AllocHGlobal(bank.Length + 16);
            IntPtr aligned = new IntPtr((raw.ToInt64() + 15) & ~15L);
            Marshal.Copy(bank, 0, aligned, bank.Length);
            uint id;
            Debug.Log("[NecroCrossbows] reload sound bank: " + AkSoundEngine.LoadBank(aligned, (uint)bank.Length, out id));
        }

        static byte[] Build()
        {
            var items = new List<byte>();
            uint count = 0;
            foreach (uint t in BruteBow) count += Add(items, t, BruteBank);
            foreach (uint t in BruteMortar) count += Add(items, t, BruteBank);
            foreach (uint t in ThiefBow) count += Add(items, t, ThiefBank);
            foreach (uint t in ThiefMortar) count += Add(items, t, ThiefBank);
            var b = new List<byte>();
            Tag(b, "BKHD"); Int(b, 28);
            Int(b, 113); Int(b, BankId); Int(b, 0); Int(b, 1); Int(b, 0x66C); Int(b, 0); Int(b, 0);
            Tag(b, "HIRC"); Int(b, (uint)items.Count + 4); Int(b, count);
            b.AddRange(items);
            return b.ToArray();
        }

        // Событие и его единственное действие «играть».
        static uint Add(List<byte> b, uint target, uint bank)
        {
            uint action = FirstId + target + 0x01000000;
            b.Add(3); Int(b, 18); Int(b, action);
            b.Add(3); b.Add(4); Int(b, target);
            b.Add(0); b.Add(0); b.Add(0); b.Add(4); Int(b, bank);
            b.Add(4); Int(b, 12); Int(b, FirstId + target); Int(b, 1); Int(b, action);
            return 2;
        }

        static void Tag(List<byte> b, string s) { foreach (char c in s) b.Add((byte)c); }
        static void Int(List<byte> b, uint v) { b.AddRange(BitConverter.GetBytes(v)); }
    }
}
