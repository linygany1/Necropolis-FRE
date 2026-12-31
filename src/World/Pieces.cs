using Necro;
using UnityEngine;

namespace NecroWorld
{
    // Когда Медноголовый раздражён, его части разлетаются. Мод оставляет им половину этого пути.
    class Pieces
    {
        const float Spread = 0.5f;

        readonly Animator animator;
        readonly Transform[] parts;
        readonly Vector3[] calm, placed;
        bool isKnown;

        public Pieces(BrazenHeadActor head)
        {
            animator = head.GetComponent<Animator>();
            parts = head.GetComponentsInChildren<Transform>(true);
            calm = new Vector3[parts.Length];
            placed = new Vector3[parts.Length];
        }

        bool IsCalm { get { return animator.GetInteger("AwareState") == 0 && !animator.IsInTransition(0); } }

        // Где части стоят, пока он спокоен.
        public void Remember()
        {
            if (animator == null || !IsCalm) return;
            for (int i = 0; i < parts.Length; i++) if (parts[i] != null) calm[i] = parts[i].localPosition;
            isKnown = true;
        }

        public void Gather()
        {
            if (!isKnown || animator == null || IsCalm) return;
            // Нулевая часть это он сам, её анимация не двигает.
            for (int i = 1; i < parts.Length; i++)
            {
                if (parts[i] == null) continue;
                Vector3 now = parts[i].localPosition;
                if (now == placed[i]) continue; // игра этот кадр пропустила: он не на экране
                parts[i].localPosition = placed[i] = Vector3.Lerp(calm[i], now, Spread);
            }
        }
    }
}
