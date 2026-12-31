using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using HBS;
using Necro;
using Necro.UI;
using NecroMods;
using UnityEngine;

namespace NecroWorld
{
    // Фразы Медноголового на всех языках игры. Добавляем их в её же таблицу строк, поэтому каждый участник видит свой язык.
    // Ключом служит сама английская фраза: у кого мода нет, тот прочтёт её. Род игра берёт по герою того, кто смотрит,
    // а фраза обращена к обидчику, поэтому у каждой фразы два ключа, женский отличается пробелом в конце.
    public static class Phrases
    {
        static readonly string[] Languages = { "en", "fr", "de", "it", "es", "pt-BR", "ru", "pl" };

        public static readonly string[][][] Answers =
        {
            new[]
            {
                new[] { "What?", "Quoi ?", "Was?", "Cosa?", "¿Qué?", "O quê?", "Что?", "Co?" },
                new[] { "What was that?", "Qu'est-ce que c'était ?", "Was war das?", "Cos'era quello?", "¿Qué ha sido eso?", "O que foi isso?", "Что это было?", "Co to było?" },
                new[] { "Was that an accident?", "C'était un accident ?", "War das ein Versehen?", "L'hai fatto per sbaglio?", "¿Ha sido sin querer?", "Foi sem querer?", "Ты это случайно?", "To było niechcący?" },
                new[] { "That tickles", "Ça chatouille", "Das kitzelt", "Mi fa il solletico", "Eso hace cosquillas", "Isso faz cócegas", "Щекотно", "To łaskocze" },
                new[] { "Careful", "Attention", "Vorsicht", "$M{Attento}$F{Attenta}", "Cuidado", "Cuidado", "Осторожнее", "Ostrożnie" }
            },
            new[]
            {
                new[] { "Enough", "Ça suffit", "Genug", "Basta", "Basta", "Chega", "Хватит", "Dość" },
                new[] { "Stop it", "Arrêtez", "Hört auf", "Smettila", "Para ya", "Pare com isso", "Прекрати", "Przestań" },
                new[] { "I am warning you", "Je vous préviens", "Ich warne Euch", "Ti avverto", "Te lo advierto", "Estou avisando", "Предупреждаю", "Ostrzegam cię" },
                new[] { "Do not do that again", "Ne refaites jamais ça", "Macht das nie wieder", "Non farlo mai più", "No vuelvas a hacerlo", "Não faça isso de novo", "Не делай так больше", "Nie rób tego więcej" }
            },
            new[]
            {
                new[] { "I warned you", "Je vous avais $M{prévenu}$F{prévenue}", "Ich habe Euch gewarnt", "Ti avevo $M{avvertito}$F{avvertita}", "Te lo advertí", "Eu avisei", "Я предупреждал", "Ostrzegałem cię" },
                new[] { "I said ENOUGH", "J'ai dit ASSEZ", "Ich sagte GENUG", "Ho detto BASTA", "He dicho BASTA", "Eu disse CHEGA", "Я сказал ХВАТИТ", "Powiedziałem DOŚĆ" },
                new[] { "Here, play for a while", "Tenez, amusez-vous un peu", "Hier, spielt ein wenig", "Tieni, gioca un po'", "Toma, juega un rato", "Tome, brinque um pouco", "На, поиграй немного", "Masz, pobaw się trochę" },
                new[] { "You need to be taught a lesson", "Il faut vous donner une leçon", "Euch muss man eine Lektion erteilen", "Devo darti una lezione", "Habrá que darte una lección", "Preciso te dar uma lição", "Надо преподать тебе урок", "Trzeba dać ci nauczkę" },
                new[] { "Do not make me angry", "Ne me mettez pas en colère", "Macht mich nicht wütend", "Non farmi arrabbiare", "No me hagas enfadar", "Não me irrite", "Не зли меня", "Nie denerwuj mnie" }
            },
            new[]
            {
                new[] { "Well, I tried to stop you", "Eh bien, j'ai essayé de vous arrêter", "Nun, ich habe versucht, Euch aufzuhalten", "Beh, ho provato a fermarti", "Bueno, intenté detenerte", "Bem, eu tentei te impedir", "Ну что же, я пытался тебя остановить", "Cóż, próbowałem cię powstrzymać" },
                new[] { "You are grounded.", "Vous êtes $M{puni}$F{punie}.", "Strafe muss sein.", "Sei in punizione.", "Estás $M{castigado}$F{castigada}.", "Você está de castigo.", "Ты $M{наказан}$F{наказана}.", "Masz karę." },
                new[] { "Settle down.", "Calmez-vous.", "Beruhigt Euch.", "Datti una calmata.", "Cálmate.", "Acalme-se.", "Уймись.", "Uspokój się." },
                new[] { "Sit.", "Assis.", "Sitz.", "$M{Seduto}$F{Seduta}.", "Siéntate.", "$M{Sentado}$F{Sentada}.", "Сидеть.", "Siad." }
            },
            new[] { new[] { "...", "...", "...", "...", "...", "...", "...", "..." } }
        };

        // Перед рыцарями со смертельным глазом.
        public static readonly string[][] Taunts =
        {
            new[] { "Think you are clever?", "Vous vous croyez $M{malin}$F{maligne} ?", "Haltet Ihr Euch für schlau?", "Ti credi $M{furbo}$F{furba}?", "¿Te crees muy $M{listo}$F{lista}?", "Você se acha $M{esperto}$F{esperta}?", "$M{Возомнил}$F{Возомнила} себя $M{умным}$F{умной}?", "Masz się za $M{mądrego}$F{mądrą}?" },
            new[] { "Think you are so cunning?", "Vous vous trouvez $M{rusé}$F{rusée} ?", "Haltet Ihr Euch für so gerissen?", "Pensi di essere così $M{astuto}$F{astuta}?", "¿Te crees tan $M{astuto}$F{astuta}?", "Você se acha tão $M{astuto}$F{astuta}?", "Думаешь, $M{такой хитрый}$F{такая хитрая}?", "Myślisz, że jesteś $M{taki sprytny}$F{taka sprytna}?" },
            new[] { "Let us make this harder", "Compliquons un peu les choses", "Machen wir es schwieriger", "Complichiamo le cose", "Vamos a complicarlo", "Vamos dificultar as coisas", "Усложним задачу", "Utrudnijmy zadanie" },
            new[] { "Misbehaving, are we?", "On fait des bêtises ?", "Treibt Ihr Unfug?", "Fai i capricci?", "¿Haciendo travesuras?", "Fazendo travessuras?", "Балуешься?", "Psocisz?" }
        };

        // Когда ударили Старика.
        public static readonly string[][] AboutOldMan =
        {
            new[] { "Why did you hit him?", "Pourquoi l'avez-vous frappé ?", "Warum habt Ihr ihn geschlagen?", "Perché l'hai colpito?", "¿Por qué le has pegado?", "Por que você bateu nele?", "Зачем ты его $M{ударил}$F{ударила}?", "Dlaczego go $M{uderzyłeś}$F{uderzyłaś}?" },
            new[] { "Well, now he is offended", "Et voilà, maintenant il est vexé", "Na toll, jetzt ist er beleidigt", "Ecco, ora si è offeso", "Vaya, ahora se ha ofendido", "Pronto, agora ele ficou ofendido", "Ну вот, теперь он обиделся", "No i proszę, teraz się obraził" },
            new[] { "You hit an old man? Have you no shame?", "Vous avez frappé un vieillard ? Vous n'avez pas honte ?", "Ihr habt einen alten Mann geschlagen? Schämt Ihr Euch nicht?", "Hai colpito un vecchio? Non ti vergogni?", "¿Has pegado a un anciano? ¿No te da vergüenza?", "Você bateu em um velhinho? Não tem vergonha?", "Ты $M{ударил}$F{ударила} старика? Тебе не стыдно?", "$M{Uderzyłeś}$F{Uderzyłaś} staruszka? Nie wstyd ci?" },
            new[] { "Oh no! Why did you kill Archmage Abraxis?! Just kidding, that was not him", "Oh non ! Pourquoi avez-vous tué l'archimage Abraxis ?! Je plaisante, ce n'était pas lui", "Oh nein! Warum habt Ihr Erzmagier Abraxis getötet?! Kleiner Scherz, das war er nicht", "Oh no! Perché hai ucciso l'arcimago Abraxis?! Scherzo, non era lui", "¡Oh, no! ¿Por qué has matado al archimago Abraxis? Es broma, no era él", "Ah, não! Por que você matou o arquimago Abraxis?! Brincadeira, não era ele", "О нет! Зачем ты $M{убил}$F{убила} Архимага Абраксиса?! Шучу, это был не он", "O nie! Dlaczego $M{zabiłeś}$F{zabiłaś} arcymaga Abraxisa?! Żartuję, to nie był on" },
            new[] { "Do you not feel sorry for him?", "Vous n'avez pas pitié de lui ?", "Tut er Euch nicht leid?", "Non ti fa pena?", "¿No te da pena?", "Você não tem pena dele?", "Тебе его не жалко?", "Nie żal ci go?" },
            new[] { "I do not like him either.", "Je ne l'aime pas non plus.", "Ich mag ihn auch nicht.", "Non piace neanche a me.", "A mí tampoco me cae bien.", "Eu também não gosto dele.", "Он мне тоже не нравится.", "Ja też go nie lubię." }
        };

        const float MoreOften = 1.25f;      // во столько раз чаще случайные фразы по ходу игры
        const float OldManPause = 1.2f;     // сначала дать заворчать самому Старику

        static readonly FieldInfo Table = AccessTools.Field(typeof(Strings), "dictionary");
        static readonly Field<GameDirector, float> IdleDelay = new Field<GameDirector, float>("nextIdleChatterDelay");
        static readonly HashSet<string> own = new HashSet<string>();
        static MonoBehaviour runner;
        static string said;

        public static void Patch(Harmony harmony, MonoBehaviour plugin)
        {
            runner = plugin;
            Type me = typeof(Phrases);
            foreach (string[] phrase in All()) { own.Add(phrase[0]); own.Add(phrase[0] + " "); }
            harmony.Patch(AccessTools.Method(typeof(Strings), "LoadLocalization"), null, new HarmonyMethod(me, "Fill"));
            if (((IDictionary)Table.GetValue(null)).Count > 0) Fill();
            harmony.Patch(AccessTools.Method(typeof(GameDirector), "ResetIdleChatter"), null, new HarmonyMethod(me, "Sooner"));
            // Старик живёт в отдельном моде, его может и не быть.
            Type oldMan = AccessTools.TypeByName("NecroMerchant.OldMan");
            MethodInfo leave = oldMan == null ? null : AccessTools.Method(oldMan, "Leave");
            if (leave != null) harmony.Patch(leave, null, new HarmonyMethod(me, "OldManHurt"));
        }

        static IEnumerable<string[]> All()
        {
            foreach (string[][] stage in Answers) foreach (string[] phrase in stage) yield return phrase;
            foreach (string[] phrase in Taunts) yield return phrase;
            foreach (string[] phrase in AboutOldMan) yield return phrase;
        }

        // Игра перечитывает таблицу при каждой смене языка.
        public static void Fill()
        {
            Dictionary<string, string> table = (Dictionary<string, string>)Table.GetValue(null);
            int language = Math.Max(0, Array.IndexOf(Languages, Strings.CurrentLang));
            foreach (string[] phrase in All())
            {
                table[phrase[0]] = ForGender(phrase[language], false);
                table[phrase[0] + " "] = ForGender(phrase[language], true);
            }
        }

        // Пишем род так же, как игра: $M{он}$F{она}.
        static string ForGender(string text, bool isFemale)
        {
            while (true)
            {
                int start = text.IndexOf('$');
                if (start < 0) return text;
                int end = text.IndexOf('}', start);
                bool keep = (text[start + 1] == 'F') == isFemale;
                text = text.Substring(0, start) + (keep ? text.Substring(start + 3, end - start - 3) : "") + text.Substring(end + 1);
            }
        }

        public static bool IsOwn(string id) { return own.Contains(id); }

        public static void Say(string[][] phrases, Actor about)
        {
            string id;
            do id = phrases[UnityEngine.Random.Range(0, phrases.Length)][0]; while (id == said && phrases.Length > 1);
            said = id;
            if (about != null && about.Body != null && about.Body.gender == ActorBody.Gender.Female) id += " ";
            LazySingletonBehavior<GameDirector>.Instance.StartBrazenHeadConvo(id, true, true); // со звуком его голоса и у всех участников
        }

        public static void Sooner(GameDirector __instance) { IdleDelay.Set(__instance, IdleDelay.Get(__instance) / MoreOften); }

        public static void OldManHurt(Actor attacker)
        {
            if (LazySingletonBehavior<NetworkManager>.Instance.IsSimulationServer) runner.StartCoroutine(Comment(attacker));
        }

        static IEnumerator Comment(Actor attacker)
        {
            yield return new WaitForSeconds(OldManPause);
            Say(AboutOldMan, attacker);
        }
    }
}
