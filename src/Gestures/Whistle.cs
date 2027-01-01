using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using HBS;
using Necro;
using UnityEngine;

namespace NecroGestures
{
    // Свист взят из звуков самой игры: так насвистывает Девар. Берём три коротких записи из файла игры
    // и загружаем отдельным маленьким банком, чтобы они звучали и там, где Девара нет.
    static class Whistle
    {
        const uint BankId = 0x5AF0B0C1, FirstEvent = 0x5AF02101, FirstAction = 0x5AF02111, FirstSound = 0x5AF02121;
        const uint PlayerBus = 1069431850;      // громкость звуков игрока
        const float Loud = 2f, Near = 8f, Far = 90f; // до Near слышно в полную силу, дальше Far не слышно
        static readonly uint[] Media = { 61756093, 979177721, 842031286 };

        static GameObject emitter;
        static bool isLoaded, hasFailed;

        public static int Count { get { return Media.Length; } }

        public static void Play(Actor hero, int which)
        {
            if (hasFailed || which < 0 || which >= Media.Length) return;
            float distance = 0f;
            if (!hero.IsLocalPlayer && ThirdPersonCameraControl.HasInstance) distance = Vector3.Distance(ThirdPersonCameraControl.Instance.transform.position, hero.Position);
            float volume = Loud * Mathf.Pow(Mathf.InverseLerp(Far, Near, distance), 1.5f);
            if (volume <= 0.01f) return;
            try
            {
                if (emitter == null)
                {
                    emitter = new GameObject("NecroGestures whistle");
                    UnityEngine.Object.DontDestroyOnLoad(emitter);
                    emitter.AddComponent<AkGameObj>();
                }
                if (!isLoaded) { Load(); isLoaded = true; }
                emitter.transform.position = hero.Position;
                AkSoundEngine.SetGameObjectOutputBusVolume(emitter, volume);
                if (AkSoundEngine.PostEvent(FirstEvent + (uint)which, emitter) == 0) throw new Exception("not playing");
            }
            catch (Exception e) { hasFailed = true; Debug.LogError("[NecroGestures] whistle: " + e); }
        }

        static void Load()
        {
            List<byte[]> media = ReadMedia(Path.Combine(Application.streamingAssetsPath, "Audio/GeneratedSoundBanks/Windows/Devar.bnk"));
            List<byte> index = new List<byte>(), data = new List<byte>(), objects = new List<byte>();
            for (int i = 0; i < Media.Length; i++)
            {
                while (data.Count % 16 != 0) data.Add(0);
                Int(index, Media[i]); Int(index, (uint)data.Count); Int(index, (uint)media[i].Length);
                data.AddRange(media[i]);
                uint n = (uint)i;
                // Звук: один раз, без положения в пространстве.
                List<byte> s = new List<byte>();
                Int(s, FirstSound + n); Int(s, 0x00040001); s.Add(0); Int(s, Media[i]); Int(s, (uint)media[i].Length); s.Add(0);
                s.Add(0); s.Add(0); s.Add(0); Int(s, PlayerBus); Int(s, 0); s.Add(0);
                s.Add(0);
                s.AddRange(SoundTail);
                objects.Add(2); Int(objects, (uint)s.Count); objects.AddRange(s);
                objects.Add(3); Int(objects, 18); Int(objects, FirstAction + n); objects.Add(3); objects.Add(4); Int(objects, FirstSound + n);
                objects.Add(0); objects.Add(0); objects.Add(0); objects.Add(4); Int(objects, BankId);
                objects.Add(4); Int(objects, 12); Int(objects, FirstEvent + n); Int(objects, 1); Int(objects, FirstAction + n);
            }
            List<byte> b = new List<byte>();
            Tag(b, "BKHD"); Int(b, 28);
            Int(b, 113); Int(b, BankId); Int(b, 0); Int(b, 1); Int(b, 0x66C); Int(b, 0); Int(b, 0);
            Tag(b, "DIDX"); Int(b, (uint)index.Count); b.AddRange(index);
            Tag(b, "DATA"); Int(b, (uint)data.Count); b.AddRange(data);
            Tag(b, "HIRC"); Int(b, (uint)objects.Count + 4); Int(b, (uint)Media.Length * 3); b.AddRange(objects);
            byte[] bank = b.ToArray();
            // Wwise читает банк прямо из этой памяти, поэтому она не освобождается; адрес кратен 16.
            IntPtr raw = Marshal.AllocHGlobal(bank.Length + 16);
            IntPtr aligned = new IntPtr((raw.ToInt64() + 15) & ~15L);
            Marshal.Copy(bank, 0, aligned, bank.Length);
            uint id;
            Debug.Log("[NecroGestures] whistle bank: " + AkSoundEngine.LoadBank(aligned, (uint)bank.Length, out id));
        }

        static readonly byte[] SoundTail = { 0, 0xC0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };

        static List<byte[]> ReadMedia(string path)
        {
            Dictionary<uint, uint[]> places = new Dictionary<uint, uint[]>();
            List<byte[]> found = new List<byte[]>();
            using (BinaryReader r = new BinaryReader(File.OpenRead(path)))
            {
                while (r.BaseStream.Position < r.BaseStream.Length)
                {
                    string tag = new string(r.ReadChars(4));
                    uint length = r.ReadUInt32();
                    long start = r.BaseStream.Position;
                    if (tag == "DIDX")
                        for (uint i = 0; i < length / 12; i++) places[r.ReadUInt32()] = new[] { r.ReadUInt32(), r.ReadUInt32() };
                    if (tag == "DATA")
                        foreach (uint id in Media)
                        {
                            r.BaseStream.Position = start + places[id][0];
                            found.Add(r.ReadBytes((int)places[id][1]));
                        }
                    r.BaseStream.Position = start + length;
                }
            }
            if (found.Count != Media.Length) throw new Exception("no media in " + path);
            return found;
        }

        static void Tag(List<byte> b, string s) { foreach (char c in s) b.Add((byte)c); }
        static void Int(List<byte> b, uint v) { b.AddRange(BitConverter.GetBytes(v)); }
    }
}
