using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Necro.UI;
using NecroMods;
using UnityEngine;

namespace NecroWorld
{
    // Строка с речью Медноголового. Игра проявляет её только пока печатает слова, поэтому короткая фраза
    // оставалась почти невидимой, а потом вспыхивала и гасла. Здесь она всегда проявляется плавно и держится, пока её не прочтут.
    public static class Speech
    {
        const float FadeIn = 0.35f, FadeOut = 0.25f;
        const float Shortest = 1.9f; // меньше этого фраза на экране не висит

        const int Head = 0, Nobody = -1;

        static readonly Field<SpeechWidget, CanvasGroup> Group = new Field<SpeechWidget, CanvasGroup>("canvasGroup");
        static readonly Field<SpeechWidget, IEnumerator> Routine = new Field<SpeechWidget, IEnumerator>("currentRoutine");
        static readonly Field<WaitForSeconds, float> Seconds = new Field<WaitForSeconds, float>("m_Seconds");
        static readonly FieldInfo Speaker = AccessTools.Field(typeof(SpeechWidget), "currentSpeaker"), Queue = AccessTools.Field(typeof(SpeechWidget), "queue");
        static readonly MethodInfo SetAlpha = AccessTools.Method(typeof(SpeechWidget), "SetCanvasAlpha"),
            Display = AccessTools.Method(typeof(SpeechWidget), "DisplayTextRoutine");

        static MonoBehaviour runner;

        public static void Patch(Harmony harmony, MonoBehaviour plugin)
        {
            runner = plugin;
            harmony.Patch(AccessTools.Method(typeof(SpeechWidget), "SayText"), new HarmonyMethod(typeof(Speech), "BeforeSay"),
                null, new HarmonyMethod(typeof(Speech), "UseOurs"));
        }

        // Новая фраза перебивает прежнюю: даём прежней погаснуть, а не пропасть.
        public static bool BeforeSay(SpeechWidget __instance, string text, bool interrupt, AudioState_ActiveSpeaker nextSpeaker, float expirationTime, float speed)
        {
            if (!interrupt || !BrazenHead.IsOwn(text) || Routine.Get(__instance) == null || Group.Get(__instance).alpha < 0.05f) return true;
            runner.StartCoroutine(Replace(__instance, () => __instance.SayText(text, true, nextSpeaker, expirationTime, speed)));
            return false;
        }

        static IEnumerator Replace(SpeechWidget widget, Action say)
        {
            IEnumerator old = Routine.Get(widget);
            widget.StopCoroutine(old);
            CanvasGroup group = Group.Get(widget);
            float from = group.alpha;
            for (float t = 0f; t < FadeOut; t += Time.unscaledDeltaTime)
            {
                if (widget == null || Routine.Get(widget) != old) break; // за это время заговорил кто-то ещё
                group.alpha = from * (1f - t / FadeOut);
                yield return null;
            }
            if (widget == null) yield break;
            group.alpha = 0f;
            say();
        }

        // Сам DisplayTextRoutine такой короткий, что движок встраивает его в SayText, и перехватить его нельзя.
        // Поэтому подменяем его вызов внутри SayText.
        public static IEnumerable<CodeInstruction> UseOurs(IEnumerable<CodeInstruction> code)
        {
            foreach (CodeInstruction c in code)
            {
                if (Equals(c.operand, Display))
                {
                    c.opcode = OpCodes.Call;
                    c.operand = AccessTools.Method(typeof(Speech), "Start");
                }
                yield return c;
            }
        }

        public static IEnumerator Start(SpeechWidget widget) { return Smooth(widget, (IEnumerator)Display.Invoke(widget, null)); }

        static IEnumerator Smooth(SpeechWidget widget, IEnumerator game)
        {
            bool begun = false;  // первая пауза прошла, на экране наши слова
            float shown = 0f;
            while (true)
            {
                int before = (int)Speaker.GetValue(widget);
                if (!game.MoveNext()) yield break;
                bool leaving = before == Head && (int)Speaker.GetValue(widget) == Nobody;
                while (leaving && shown < Shortest && ((ICollection)Queue.GetValue(widget)).Count == 0)
                {
                    shown += Time.deltaTime;
                    Show(widget, shown);
                    yield return null;
                }
                WaitForSeconds pause = game.Current as WaitForSeconds;
                float left = pause == null ? 0f : Seconds.Get(pause);
                do
                {
                    if (begun && (int)Speaker.GetValue(widget) == Head) Show(widget, shown);
                    yield return null;
                    if (begun) shown += Time.deltaTime;
                    left -= Time.deltaTime;
                }
                while (left > 0f);
                if (pause != null) begun = true;
            }
        }

        static void Show(SpeechWidget widget, float shown)
        {
            SetAlpha.Invoke(widget, new object[] { Mathf.SmoothStep(0f, 1f, shown / FadeIn) });
        }
    }
}
