using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace NecroMods
{
    // Проверяет на GitHub новую версию своего мода, скачивает её и кладёт на место файла мода.
    // Заработает она со следующего запуска. Принимаются только версии с подписью автора.
    public class Updater : MonoBehaviour
    {
        const string PublicKey = "<RSAKeyValue><Modulus>z320AaVtNw/Hd8BKXbAjLplmrWOoQr6HHm9d3b8tBd5eRr5XOl8ncQBxied9QkpWtpG+n+aeNsV3McqmqtXQN2rAkQPfNCKCxRt87BCt6f1KhNhTjfAREP9daL/HtCwrGQiT5Go2wSz9Fo1bBIACpWKDVNHOhzkQpzNQdtv35d8LXd5VK57pZvBlfll78wWHSiE3nKt1e6bmmiiKR5TlbcndQNrzC+NmWnbP0qhwpxKe6sI1Tc1THALiCDGxMSW/bxPkt9oeNzmAK06k2rNoAzeStcN1nzbr2GhdbryXKcmB9F6asertEQAJtpwUyiPhqldGmXYollr1AJe4FGCSUQ==</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>";
        const string Url = "https://raw.githubusercontent.com/linygany1/necropolis-staff-mod/main/update/";
        const float Timeout = 30f;

        string mod, title, file;
        Version current;
        Banner banner;

        // height: место строки на экране.
        public static void Attach(BaseUnityPlugin plugin, float height)
        {
            BepInPlugin meta = plugin.Info.Metadata;
            string file = plugin.Info.Location, old = file + ".old";
            try { if (File.Exists(old)) File.Delete(old); }
            catch (Exception e) { Debug.Log("[" + meta.GUID + "] cleanup: " + e.Message); }
            ConfigEntry<bool> enabled = plugin.Config.Bind("Update", "AutoUpdate", true, "Скачивать новые версии мода с GitHub");
            if (!enabled.Value) return;
            Updater u = plugin.gameObject.AddComponent<Updater>();
            u.mod = Assembly.GetExecutingAssembly().GetName().Name;
            u.title = meta.Name;
            u.file = file;
            u.current = meta.Version;
            u.banner = Banner.Create(plugin.gameObject, height);
        }

        IEnumerator Start()
        {
            yield return new WaitForSeconds(3f);
            string root = Url + mod + "/";
            WWW www = new WWW(root + "manifest.txt?t=" + DateTime.UtcNow.Ticks);
            float started = Time.realtimeSinceStartup;
            while (!www.isDone && Time.realtimeSinceStartup - started < Timeout) yield return null;
            string text = Text(www);
            if (text == null) yield break;

            Manifest m = null;
            try { m = Manifest.Parse(mod, text); }
            catch (Exception e) { Log("update manifest: " + e.Message); }
            if (m == null) { Debug.LogError("[" + mod + "] update rejected: bad manifest"); yield break; }
            if (m.Version.CompareTo(current) <= 0) { Log("up to date"); yield break; }

            www = new WWW(root + mod + "-" + m.Version + ".dll");
            started = Time.realtimeSinceStartup;
            while (!www.isDone && Time.realtimeSinceStartup - started < Timeout) yield return null;
            if (Text(www) == null) yield break;
            if (!m.Matches(www.bytes)) { Debug.LogError("[" + mod + "] update rejected: wrong file"); yield break; }
            try
            {
                Replace(file, www.bytes);
                Log("update downloaded: " + m.Version);
                banner.Say(title + ": обновлён до " + m.Version + ". Заработает после перезапуска игры.", 10f);
            }
            catch (Exception e) { Debug.LogError("[" + mod + "] update not saved: " + e.Message); }
        }

        void Log(string text) { Debug.Log("[" + mod + "] " + text); }

        string Text(WWW www)
        {
            if (!www.isDone) { Log("update check: timeout"); return null; }
            if (!string.IsNullOrEmpty(www.error)) { Log("update check: " + www.error); return null; }
            return www.text;
        }

        // Работающий файл нельзя переписать, но можно переименовать. Новый встаёт на место уже целым,
        // а если это не вышло, возвращается прежний.
        public static void Replace(string file, byte[] bytes)
        {
            string fresh = file + ".new", old = file + ".old";
            File.WriteAllBytes(fresh, bytes);
            if (File.Exists(old)) File.Delete(old);
            File.Move(file, old);
            try { File.Move(fresh, file); }
            catch (Exception) { File.Move(old, file); throw; }
        }

        // Три строки: версия, SHA-256 файла, подпись.
        public class Manifest
        {
            public Version Version;
            public string Hash;

            public static Manifest Parse(string mod, string text)
            {
                string[] lines = text.Replace("\r", "").Trim().Split('\n');
                if (lines.Length != 3) return null;
                Version v = ParseVersion(lines[0]);
                if (v == null || !Signed(mod + "|" + lines[0] + "|" + lines[1], lines[2])) return null;
                return new Manifest { Version = v, Hash = lines[1] };
            }

            public bool Matches(byte[] file)
            {
                StringBuilder sb = new StringBuilder();
                foreach (byte b in new SHA256Managed().ComputeHash(file)) sb.Append(b.ToString("x2"));
                return sb.ToString() == Hash;
            }
        }

        // Только вид 1.2.3: строка идёт в адрес.
        static Version ParseVersion(string s)
        {
            string[] parts = s.Split('.');
            if (parts.Length != 3) return null;
            int[] n = new int[3];
            for (int i = 0; i < 3; i++)
                if (parts[i].Length > 5 || !int.TryParse(parts[i], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out n[i])) return null;
            Version v = new Version(n[0], n[1], n[2]);
            return v.ToString() == s ? v : null;
        }

        static bool Signed(string text, string signature)
        {
            RSACryptoServiceProvider rsa = new RSACryptoServiceProvider();
            rsa.PersistKeyInCsp = false;
            rsa.FromXmlString(PublicKey);
            // Mono в игре не умеет RSA-SHA256. Подписан короткий текст, сам файл сверяется по SHA-256 из него.
            return rsa.VerifyData(Encoding.UTF8.GetBytes(text), "SHA1", Convert.FromBase64String(signature));
        }
    }
}
