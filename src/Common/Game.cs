using HBS;
using Necro;
using UnityEngine;

namespace NecroMods
{
    // Общее для всех трёх модов. Попадает внутрь каждого из них, поэтому моды друг от друга не зависят.
    public static class Game
    {
        // Таблицы игры или null, пока игра их не загрузила. Сам объект должна создать игра, а не мод.
        public static DataManager Data
        {
            get
            {
                if (!LazySingletonBehavior<DataManager>.HasInstance) return null;
                DataManager data = LazySingletonBehavior<DataManager>.Instance;
                return data != null && data.IsReady ? data : null;
            }
        }

        // Прежний мод (один на всё, без BepInEx) вписан прямо в файл игры. Вместе с ним новые работать не должны.
        public static bool HasOldMod()
        {
            foreach (System.Reflection.AssemblyName name in typeof(DataManager).Assembly.GetReferencedAssemblies())
                if (name.Name == "NecroStaffMod") return true;
            return false;
        }
    }

    // Строка на экране, гаснет сама.
    // Создавать не раньше первого кадра: BepInEx запускает моды до того, как движок готов рисовать текст, и игра падает.
    public class Banner : MonoBehaviour
    {
        float height;
        string text;
        float until;

        // height: доля высоты экрана, у каждого мода своя, чтобы строки не ложились друг на друга.
        public static Banner Create(GameObject host, float height)
        {
            Banner b = host.AddComponent<Banner>();
            b.height = height;
            return b;
        }

        public void Say(string text, float seconds = 1.5f)
        {
            this.text = text;
            until = Time.realtimeSinceStartup + seconds;
        }

        void OnGUI()
        {
            if (text == null || Time.realtimeSinceStartup > until) return;
            GUIStyle style = new GUIStyle(GUI.skin.label);
            style.alignment = TextAnchor.MiddleCenter;
            style.fontSize = Mathf.Max(16, Screen.height / 45);
            Rect r = new Rect(0, Screen.height * height, Screen.width, style.fontSize * 2f);
            style.normal.textColor = Color.black;
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, style);
            style.normal.textColor = Color.white;
            GUI.Label(r, text, style);
        }
    }
}
