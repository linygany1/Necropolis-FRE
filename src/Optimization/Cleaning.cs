using System;
using System.Runtime.InteropServices;
using HarmonyLib;
using HBS;
using Necro;
using Necro.UI;
using NecroMods;
using UnityEngine;

namespace NecroOptimization
{
    // Время от времени игра чистит память, и на этом замирает: выброшенные комнаты и вещи занимают её почти на десятую
    // долю секунды, мелкий мусор на две-три сотых. Обычно это приходится на бег или бой, и камера дёргается.
    // Здесь то же самое делается, пока игрок стоит, смотрит в меню или ждёт загрузки. Если такой минуты долго нет
    // или память кончается, чистка идёт как обычно.
    static class Cleaning
    {
        const float Patience = 120f;            // дольше этого чистку не откладываем
        const ulong LowMemory = 700UL << 20;    // или если игре осталось меньше этого
        const float Rest = 0.6f;                // столько игрок должен стоять
        const float SmallGap = 20f;             // мелкий мусор не чаще
        const long SmallLoad = 4L << 20;        // и если его накопилось хотя бы столько

        static readonly Field<GameDirector, AsyncOperation> Unloading = new Field<GameDirector, AsyncOperation>("assetUnloadOp");

        static bool isAsked;
        static float asked, restedSince, lastSmall, nextMemoryCheck;
        static Vector3 place;
        static Quaternion view;
        static bool isLow;
        static int collections;
        static long clean;

        public static void Patch(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(GameDirector), "MemoryFlush"), new HarmonyMethod(typeof(Cleaning), "Flush"));
        }

        // Игра просит об этом на каждом кадре, пока чистка не пройдёт.
        public static bool Flush(GameDirector __instance, ref AsyncOperation __result)
        {
            if (!isAsked) asked = Time.realtimeSinceStartup;
            isAsked = true;
            if (IsResting || isLow || Time.realtimeSinceStartup - asked > Patience) { isAsked = false; return true; }
            __result = Unloading.Get(__instance);
            return false;
        }

        static bool IsResting { get { return Time.realtimeSinceStartup - restedSince > Rest; } }

        public static void Update()
        {
            Watch();
            float now = Time.realtimeSinceStartup;
            if (now > nextMemoryCheck)
            {
                nextMemoryCheck = now + 2f;
                isLow = Free() < LowMemory;
            }
            int count = GC.CollectionCount(0);
            if (count != collections)
            {
                collections = count;
                lastSmall = now;
                clean = GC.GetTotalMemory(false);
            }
            if (!IsResting || now - lastSmall < SmallGap || GC.GetTotalMemory(false) - clean < SmallLoad) return;
            GC.Collect();
        }

        // Стоит ли сейчас игрок: ни шага, ни поворота камеры, ни боя. Меню и загрузка тоже подходят.
        static void Watch()
        {
            float now = Time.realtimeSinceStartup;
            Actor hero = ThirdPersonCameraControl.HasInstance ? ThirdPersonCameraControl.Instance.CharacterActor : null;
            if (hero == null || hero.Body == null || !hero.IsAlive) return; // отсчёт продолжается
            if (LazySingletonBehavior<UIManager>.HasInstance && LazySingletonBehavior<UIManager>.Instance.IsMenusActive) return;
            Transform camera = ThirdPersonCameraControl.Instance.transform;
            Vector3 position = hero.Position;
            Quaternion rotation = camera.rotation;
            bool moved = (position - place).sqrMagnitude > 0.0001f || Quaternion.Angle(rotation, view) > 0.1f;
            place = position;
            view = rotation;
            if (moved || hero.IsAttacking || LazySingletonBehavior<GameDirector>.HasInstance && LazySingletonBehavior<GameDirector>.Instance.inCombat) restedSince = now;
        }

        // Сколько адресов осталось у игры. Она 32-разрядная, и больше четырёх гигабайт ей не взять, сколько бы их ни было у компьютера.
        static ulong Free()
        {
            MemoryStatus status = new MemoryStatus();
            status.Length = (uint)Marshal.SizeOf(typeof(MemoryStatus));
            return GlobalMemoryStatusEx(ref status) ? status.AvailableVirtual : ulong.MaxValue;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, AvailableExtended;
        }

        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    }
}
