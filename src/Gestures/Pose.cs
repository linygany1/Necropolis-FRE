using System.Collections.Generic;
using Necro;
using UnityEngine;

namespace NecroGestures
{
    public enum Kind { None, Whistle, Wave, Point, Sit }

    // Движения без файлов анимации: после обычной анимации мод сам ставит кости героя, а перед следующим кадром возвращает их на место.
    // Размеры берутся у самого скелета, поэтому поза подходит и худому, и широкому герою.
    class Pose
    {
        class Limb
        {
            public Transform Upper, Middle, End;           // плечо, локоть, кисть или бедро, колено, стопа
            public Transform Fingers, Thumb, Held;
            public readonly List<Transform[]> Hand = new List<Transform[]>(); // указательный, средний, безымянный, мизинец; у каждого три сустава и кончик
            public float Length { get { return (Middle.position - Upper.position).magnitude + (End.position - Middle.position).magnitude; } }
        }

        readonly Transform body, pelvis, head;
        readonly Transform[] spine = new Transform[3];
        readonly Limb right, left, rightLeg, leftLeg;
        readonly List<Transform> moved = new List<Transform>();
        readonly Quaternion[] rotations;
        Vector3 pelvisPlace;
        readonly bool isBroad; // у Громилы рот ниже кости головы, у Чёрного стража выше
        bool isPosed;

        public bool IsReady { get { return rotations != null; } }

        public Pose(Actor actor)
        {
            body = actor.Body.transform;
            Dictionary<string, Transform> bones = new Dictionary<string, Transform>();
            foreach (Transform t in body.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("j_") && !bones.ContainsKey(t.name)) bones[t.name] = t;
            if (!bones.TryGetValue("j_pelvis", out pelvis) || !bones.TryGetValue("j_head", out head)) return;
            for (int i = 0; i < 3; i++) if (!bones.TryGetValue("j_spine_0" + (i + 1), out spine[i])) return;
            right = Arm(bones, "j_r_");
            left = Arm(bones, "j_l_");
            rightLeg = Leg(bones, "j_r_");
            leftLeg = Leg(bones, "j_l_");
            if (right == null || left == null || rightLeg == null || leftLeg == null) return;
            isBroad = (right.Upper.position - left.Upper.position).magnitude > 0.66f * body.lossyScale.y;
            moved.Add(pelvis);
            moved.AddRange(spine);
            moved.Add(head);
            foreach (Limb l in new[] { right, left, rightLeg, leftLeg })
            {
                moved.Add(l.Upper); moved.Add(l.Middle); moved.Add(l.End);
                foreach (Transform[] finger in l.Hand) for (int i = 0; i < 3; i++) moved.Add(finger[i]);
            }
            rotations = new Quaternion[moved.Count];
        }

        static Limb Arm(Dictionary<string, Transform> bones, string side)
        {
            Limb l = new Limb();
            if (!bones.TryGetValue(side + "shoulder", out l.Upper) || !bones.TryGetValue(side + "elbow", out l.Middle) || !bones.TryGetValue(side + "wrist", out l.End)
                || !bones.TryGetValue(side + "middle_01", out l.Fingers) || !bones.TryGetValue(side + "thumb_01", out l.Thumb)) return null;
            bones.TryGetValue(side + "weapon", out l.Held);
            foreach (string finger in new[] { "index_0", "middle_0", "ring_0", "pinky_0" })
            {
                Transform[] joints = new Transform[4];
                bool isWhole = true;
                for (int i = 0; i < 3; i++) isWhole &= bones.TryGetValue(side + finger + (i + 1), out joints[i]);
                if (!isWhole || joints[2].childCount == 0) continue;
                joints[3] = joints[2].GetChild(0);
                l.Hand.Add(joints);
            }
            return l;
        }

        static Limb Leg(Dictionary<string, Transform> bones, string side)
        {
            Limb l = new Limb();
            if (!bones.TryGetValue(side + "knee", out l.Middle)) return null;
            if (!bones.TryGetValue(side + "foot", out l.End) && !bones.TryGetValue(side + "ankle", out l.End)) return null;
            l.Upper = l.Middle.parent;
            return l.End.IsChildOf(l.Middle) ? l : null;
        }

        public void Restore()
        {
            if (!isPosed) return;
            isPosed = false;
            if (body == null) return;
            for (int i = 0; i < rotations.Length; i++) if (moved[i] != null) moved[i].localRotation = rotations[i];
            pelvis.localPosition = pelvisPlace;
        }

        // weight: от 0 (обычная анимация) до 1 (жест целиком), time: сколько жест уже длится, pitch: выше или ниже показывает рука.
        public void Apply(Kind kind, float weight, float time, float pitch, bool leftBusy, float blade)
        {
            Restore();
            if (body == null || weight <= 0f) return;
            for (int i = 0; i < rotations.Length; i++) rotations[i] = moved[i].localRotation;
            pelvisPlace = pelvis.localPosition;
            isPosed = true;
            if (kind == Kind.Sit) { Sit(weight); return; }
            if (kind == Kind.Whistle) Whistle(time, leftBusy);
            else if (kind == Kind.Wave) Wave(time, leftBusy);
            else Point(pitch, blade);
            Blend(weight);
        }

        void Blend(float weight)
        {
            for (int i = 0; i < rotations.Length; i++) moved[i].localRotation = Quaternion.Slerp(rotations[i], moved[i].localRotation, weight);
        }

        void Lean(float degrees, float turn)
        {
            foreach (Transform s in spine) s.rotation = Quaternion.AngleAxis(turn / 3f, Vector3.up) * Quaternion.AngleAxis(degrees / 3f, body.right) * s.rotation;
        }

        // Голову немного назад, два пальца к губам. Если левая рука занята щитом, обходимся без неё.
        void Whistle(float time, bool busy)
        {
            float blow = Mathf.Clamp01((time - 0.25f) / 0.12f);
            Lean(busy ? 9f * blow - 5f : -4f, 0f);
            head.rotation = Quaternion.AngleAxis(-9f * blow, body.right) * head.rotation;
            if (busy) return;
            float size = left.Length;
            Vector3 mouth = head.position + body.forward * 0.28f * size + Vector3.up * (isBroad ? -0.1f : 0.05f);
            Vector3 fingers = (body.right * 0.75f + Vector3.up * 0.55f - body.forward * 0.25f).normalized;
            float hand = (left.Fingers.position - left.End.position).magnitude * 1.7f;
            Reach(left, mouth - fingers * hand, -body.right * 0.8f - Vector3.up);
            Turn(left, fingers, Vector3.up);
            Spread(left, 2);
        }

        // Рука поднята выше головы и качается из стороны в сторону.
        void Wave(float time, bool busy)
        {
            float swing = Mathf.Sin(Mathf.Max(0f, time - 0.15f) * 2f * Mathf.PI * 1.7f);
            Lean(-3f, 0f);
            float size = left.Length;
            Vector3 place = left.Upper.position + (-body.right * (0.42f + 0.22f * swing) + Vector3.up * 0.82f + body.forward * 0.16f) * size;
            Reach(left, place, -body.right - Vector3.up * 0.4f);
            Turn(left, Vector3.up - body.right * (0.1f + 0.45f * swing), body.right);
            if (!busy) Spread(left, 4);
        }

        // С оружием в руке показывает им, с пустой рукой пальцем.
        void Point(float pitch, float blade)
        {
            Vector3 way = Quaternion.AngleAxis(pitch, body.right) * body.forward;
            Lean(3f, -14f);
            head.rotation = Quaternion.AngleAxis(14f, Vector3.up) * head.rotation;
            Reach(right, right.Upper.position + (way + body.right * 0.05f) * right.Length * 0.97f, body.right * 0.6f - Vector3.up);
            if (right.Held != null && blade > 0.45f)
            {
                right.End.rotation = Quaternion.FromToRotation(-right.Held.right, way) * right.End.rotation;
                return;
            }
            Turn(right, way, -body.right);
            Spread(right, 1);
        }

        // Первые несколько пальцев выпрямить, остальные согнуть к ладони.
        void Spread(Limb l, int straight)
        {
            Vector3 way = (l.Fingers.position - l.End.position).normalized;
            Vector3 palm = Vector3.Cross(way, l.Thumb.position - l.End.position) * (l == right ? 1f : -1f);
            Vector3 axis = Vector3.Cross(way, palm).normalized;
            for (int f = 0; f < l.Hand.Count; f++)
                for (int i = 0; i < 3; i++)
                {
                    Transform joint = l.Hand[f][i];
                    Vector3 to = f < straight ? way : Quaternion.AngleAxis(75f * (i + 1), axis) * way;
                    joint.rotation = Quaternion.FromToRotation(l.Hand[f][i + 1].position - joint.position, to) * joint.rotation;
                }
        }

        // Сидит на земле, колени подняты, руки лежат на них. Стопы почти не сдвигаются, поэтому садится он назад, как живой.
        void Sit(float s)
        {
            float leg = rightLeg.Length;
            Vector3 rightFoot = rightLeg.End.position, leftFoot = leftLeg.End.position;
            Quaternion rightSole = rightLeg.End.rotation, leftSole = leftLeg.End.rotation;
            Vector3 ground = body.position;
            ground.y = (rightFoot.y + leftFoot.y) * 0.5f;
            float hips = (rightLeg.Upper.position.y + leftLeg.Upper.position.y) * 0.5f - pelvis.position.y;
            Vector3 seat = ground - body.forward * 0.34f * leg + Vector3.up * (SeatHeight * leg - hips);
            float fall = s, back = Mathf.SmoothStep(0f, 1f, s * 1.25f);
            Vector3 place = pelvis.position;
            pelvis.position = new Vector3(Mathf.Lerp(place.x, seat.x, back), Mathf.Lerp(place.y, seat.y, fall), Mathf.Lerp(place.z, seat.z, back));
            float bow = Mathf.Sin(s * Mathf.PI); // на полпути наклоняется вперёд, чтобы не упасть
            pelvis.rotation = Quaternion.AngleAxis(-14f * s + 22f * bow, body.right) * pelvis.rotation;
            Lean(26f * s + 14f * bow, 0f);
            head.rotation = Quaternion.AngleAxis(-10f * s - 16f * bow, body.right) * head.rotation;
            Plant(rightLeg, rightFoot, rightSole, ground, body.right, leg, s);
            Plant(leftLeg, leftFoot, leftSole, ground, -body.right, leg, s);
            Rest(right, rightLeg, body.right, s);
            Rest(left, leftLeg, -body.right, s);
        }

        const float SeatHeight = 0.16f; // от бедра до земли, в долях длины ноги

        void Plant(Limb l, Vector3 foot, Quaternion sole, Vector3 ground, Vector3 side, float leg, float s)
        {
            Vector3 to = ground + body.forward * 0.24f * leg + side * 0.2f * leg;
            to.y = foot.y;
            Reach(l, Vector3.Lerp(foot, to, s), body.forward * (1f - s) + Vector3.up * s + side * 0.35f);
            l.End.rotation = sole;
        }

        void Rest(Limb arm, Limb l, Vector3 side, float s)
        {
            Quaternion upper = arm.Upper.localRotation, middle = arm.Middle.localRotation, end = arm.End.localRotation;
            Vector3 knee = l.Middle.position;
            Reach(arm, knee + Vector3.up * 0.1f * arm.Length + body.forward * 0.02f - side * 0.04f, side - Vector3.up * 0.5f);
            Turn(arm, body.forward - Vector3.up * 0.7f - side * 0.25f, -side);
            float w = Mathf.SmoothStep(0f, 1f, s);
            arm.Upper.localRotation = Quaternion.Slerp(upper, arm.Upper.localRotation, w);
            arm.Middle.localRotation = Quaternion.Slerp(middle, arm.Middle.localRotation, w);
            arm.End.localRotation = Quaternion.Slerp(end, arm.End.localRotation, w);
        }

        // Повернуть кисть: куда смотрят пальцы и куда большой палец.
        static void Turn(Limb l, Vector3 fingers, Vector3 thumb)
        {
            Quaternion now = Quaternion.LookRotation(l.Fingers.position - l.End.position, l.Thumb.position - l.End.position);
            l.End.rotation = Quaternion.LookRotation(fingers, thumb) * Quaternion.Inverse(now) * l.End.rotation;
        }

        // Согнуть руку или ногу так, чтобы конец попал в точку, а сустав смотрел в сторону pole.
        static void Reach(Limb l, Vector3 target, Vector3 pole)
        {
            Vector3 s = l.Upper.position;
            float upper = (l.Middle.position - s).magnitude, lower = (l.End.position - l.Middle.position).magnitude;
            Vector3 to = target - s;
            float d = Mathf.Clamp(to.magnitude, Mathf.Abs(upper - lower) + 0.01f, (upper + lower) * 0.995f);
            Vector3 n = to.normalized;
            Vector3 side = (pole - n * Vector3.Dot(pole, n)).normalized;
            float along = (d * d + upper * upper - lower * lower) / (2f * d);
            Vector3 middle = s + n * along + side * Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
            l.Upper.rotation = Quaternion.FromToRotation(l.Middle.position - s, middle - s) * l.Upper.rotation;
            l.Middle.rotation = Quaternion.FromToRotation(l.End.position - l.Middle.position, s + n * d - l.Middle.position) * l.Middle.rotation;
        }
    }
}
