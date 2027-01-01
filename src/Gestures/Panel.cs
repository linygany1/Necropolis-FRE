using UnityEngine;

namespace NecroGestures
{
    // Небольшое окно с четырьмя жестами. Игра под ним не останавливается. Пока окно закрыто, компонент выключен:
    // даже пустой OnGUI мусорит в памяти на каждом кадре.
    public class Panel : MonoBehaviour
    {
        public static KeyCode Key = KeyCode.F;
        static readonly string[] Names = { "Свистнуть", "Помахать рукой", "Указать вперёд", "Сесть на землю" };
        const float Width = 300f, Row = 34f;

        static Panel window;
        static int closedAt = -1;
        GUIStyle frame, title, line;

        // Кадр, на котором выбрали жест, тоже считается: та же цифра не должна сменить оружие.
        public static bool IsOpen { get { return window != null && window.enabled || Time.frameCount - closedAt < 2; } }

        public static void Toggle()
        {
            if (window == null)
            {
                GameObject host = new GameObject("NecroGestures panel");
                DontDestroyOnLoad(host);
                window = host.AddComponent<Panel>();
                window.useGUILayout = false;
            }
            else if (window.enabled) Close();
            else window.enabled = true;
        }

        public static void Close()
        {
            if (window == null || !window.enabled) return;
            window.enabled = false;
            closedAt = Time.frameCount;
        }

        // Номер выбранного жеста или 0.
        public static int Choice()
        {
            if (window == null || !window.enabled) return 0;
            for (int i = 0; i < Names.Length; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i)) return i + 1;
            return 0;
        }

        void OnGUI()
        {
            if (frame == null) Prepare();
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float height = Row * (Names.Length + 1) + 24f;
            Rect r = new Rect(Screen.width / scale * 0.62f, 1080f * 0.5f, Width, height);
            GUI.Box(r, GUIContent.none, frame);
            GUI.Label(new Rect(r.x + 20f, r.y + 10f, Width - 40f, Row), "Жесты", title);
            for (int i = 0; i < Names.Length; i++)
                GUI.Label(new Rect(r.x + 20f, r.y + 12f + Row * (i + 1), Width - 40f, Row), "<color=#F2C96B>" + (i + 1) + "</color>   " + Names[i], line);
        }

        void Prepare()
        {
            Texture2D back = new Texture2D(1, 1);
            back.SetPixel(0, 0, new Color(0.05f, 0.05f, 0.07f, 0.86f));
            back.Apply();
            back.hideFlags = HideFlags.HideAndDontSave;
            frame = new GUIStyle();
            frame.normal.background = back;
            line = new GUIStyle(GUI.skin.label) { fontSize = 22, richText = true, alignment = TextAnchor.MiddleLeft };
            line.normal.textColor = Color.white;
            title = new GUIStyle(line) { fontSize = 18 };
            title.normal.textColor = new Color(0.7f, 0.7f, 0.75f);
        }
    }
}
