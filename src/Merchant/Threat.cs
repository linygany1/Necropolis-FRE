using System.Collections.Generic;
using Necro;
using UnityEngine;

namespace NecroMerchant
{
    // Старик отмахивается посохом от обидчика. Такого движения в игре нет, поэтому после обычной анимации мод сам ставит спину, руку и посох.
    class Threat
    {
        const float RaiseTime = 0.45f;
        const float Lift = 0.3f, Reach = 0.28f;     // насколько поднять руку и вынести её вперёд, в метрах
        const float Sweep = 0.24f;                  // и на сколько она ходит в стороны
        const float Swing = 58f, Tilt = 48f;        // на сколько градусов посох ходит в стороны и насколько наклонён к обидчику
        const float Lean = 16f;                     // насколько вместе с ним поворачивается грудь
        const float Shakes = 1.25f;                 // взмахов туда и обратно в секунду
        const float Turn = 55f;                     // дальше этого не оборачивается

        readonly Actor man, attacker;
        readonly Transform body, spine, chest, upper, roll, elbow, hand, staff;
        readonly Transform[] moved;
        readonly Quaternion[] rotations;
        readonly float started = Time.time;
        Vector3 staffPlace;
        bool posed;

        public Threat(Actor man, Actor attacker)
        {
            this.man = man;
            this.attacker = attacker;
            body = man.Body.transform;
            Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
            foreach (Transform t in body.GetComponentsInChildren<Transform>(true)) bones[t.name] = t;
            if (!bones.TryGetValue("j_r_weapon", out staff)) return;
            // Посох привязан к правой руке, но держать его он может и левой.
            Transform left, right;
            if (!bones.TryGetValue("j_lf_hand", out left) || !bones.TryGetValue("j_rt_hand", out right)) { staff = null; return; }
            string side = Vector3.Distance(left.position, staff.position) < Vector3.Distance(right.position, staff.position) ? "j_lf_" : "j_rt_";
            hand = side == "j_lf_" ? left : right;
            if (!bones.TryGetValue(side + "shoulder", out upper) || !bones.TryGetValue(side + "shoulder_roll_1", out roll) || !bones.TryGetValue(side + "elbow", out elbow)
                || !bones.TryGetValue("j_spine_1", out spine) || !bones.TryGetValue("j_spine_3", out chest)) { staff = null; return; }
            moved = new[] { spine, chest, upper, roll, elbow, hand, staff };
            rotations = new Quaternion[moved.Length];
        }

        public void Restore()
        {
            if (!posed) return;
            posed = false;
            if (staff == null) return;
            for (int i = 0; i < moved.Length; i++) moved[i].localRotation = rotations[i];
            staff.localPosition = staffPlace;
        }

        public void Pose()
        {
            if (staff == null || man == null) return;
            Restore();
            for (int i = 0; i < moved.Length; i++) rotations[i] = moved[i].localRotation;
            staffPlace = staff.localPosition;
            posed = true;

            float t = Time.time - started, weight = Mathf.SmoothStep(0f, 1f, t / RaiseTime);
            float wave = Mathf.Sin(Mathf.Max(0f, t - RaiseTime * 0.5f) * Shakes * 2f * Mathf.PI);

            // Повернуться к обидчику и выпрямиться.
            float yaw = 0f;
            if (attacker != null)
            {
                Vector3 to = body.InverseTransformPoint(attacker.Position);
                yaw = Mathf.Clamp(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, -Turn, Turn);
            }
            spine.rotation = Quaternion.AngleAxis(yaw * weight, Vector3.up) * spine.rotation;
            Vector3 forward = Quaternion.AngleAxis(yaw, Vector3.up) * body.forward, across = Vector3.Cross(Vector3.up, forward);
            chest.rotation = Quaternion.AngleAxis(Lean * wave * weight, Vector3.up) * Quaternion.AngleAxis(-6f * weight, across) * chest.rotation;

            // Посох остаётся в той же ладони и качается вместе с ней.
            Vector3 grip = Quaternion.Inverse(hand.rotation) * (staff.position - hand.position);
            Quaternion hold = Quaternion.Inverse(hand.rotation) * staff.rotation;
            Quaternion shake = Quaternion.AngleAxis(Swing * wave * weight, Vector3.up) * Quaternion.AngleAxis(Tilt * weight, across) * hand.rotation;
            Vector3 place = hand.position + (Vector3.up * Lift + forward * Reach + across * Sweep * wave) * weight;
            Bend(place, Vector3.Cross(Vector3.up, place - upper.position));
            hand.rotation = shake;
            staff.rotation = hand.rotation * hold;
            staff.position = hand.position + hand.rotation * grip;
        }

        // Согнуть руку так, чтобы ладонь попала в нужное место. Плечо из двух частей, их поворачиваем вместе.
        void Bend(Vector3 to, Vector3 pole)
        {
            float a = Vector3.Distance(upper.position, elbow.position), b = Vector3.Distance(elbow.position, hand.position);
            Vector3 way = to - upper.position;
            float d = Mathf.Clamp(way.magnitude, Mathf.Abs(a - b) + 0.01f, (a + b) * 0.995f);
            way.Normalize();
            // Локоть остаётся с той же стороны, где был.
            Vector3 bend = Vector3.ProjectOnPlane(elbow.position - upper.position, way);
            bend = bend.sqrMagnitude > 0.0001f ? bend.normalized : pole.normalized;
            float along = (d * d + a * a - b * b) / (2f * d);
            Vector3 joint = upper.position + way * along + bend * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
            Quaternion turn = Quaternion.FromToRotation(elbow.position - upper.position, joint - upper.position);
            Quaternion rolled = turn * roll.rotation;
            upper.rotation = turn * upper.rotation;
            roll.rotation = rolled;
            elbow.rotation = Quaternion.FromToRotation(hand.position - elbow.position, upper.position + way * d - elbow.position) * elbow.rotation;
        }
    }
}
