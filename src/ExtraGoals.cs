using RootMotion.FinalIK;
using UnityEngine;

namespace Rycia.ExtendedTracking
{
    public sealed class ExtraGoals
    {
        readonly IKSolverVR solver;
        readonly VRIK.References bones;
        readonly Transform owner;
        readonly Transform[] goals = new Transform[5], saved = new Transform[5];
        readonly float[] weights = new float[5], original = new float[5];
        readonly Vector3[] filtered = new Vector3[5];
        readonly Vector3[] mounts = new Vector3[4];
        Quaternion neutral, torso;
        bool calibrated;
        float roll;
        public bool Adaptive = true;
        public Quaternion? PelvisFrame;
        public float Arms = .90f, Legs = .85f, Chest = .80f;
        public bool Ready => calibrated;

        public ExtraGoals(IKSolverVR solver, VRIK.References bones, Transform owner)
        {
            this.solver = solver;
            this.bones = bones;
            this.owner = owner;
        }

        public Transform Joint(int i) => i == 0 ? bones.leftForearm : i == 1 ? bones.rightForearm :
            i == 2 ? bones.leftCalf : i == 3 ? bones.rightCalf : bones.chest;

        public bool Supports(int i) => i >= 0 && i < 5 && Joint(i) &&
            (i == 0 ? solver.leftArm != null : i == 1 ? solver.rightArm != null :
             i == 2 ? solver.leftLeg != null : i == 3 ? solver.rightLeg != null :
             solver.spine != null && solver.spine.headTarget);

        public void SetMount(int i, Vector3 mount) => mounts[i] = Vector3.ClampMagnitude(mount, .18f);

        public void SetNeutral(Quaternion value)
        {
            neutral = value;
            calibrated = true;
        }

        public Vector3 Target(int i) => goals[i] && weights[i] > 0 ? goals[i].position : Joint(i).position;

        public static float Gain(float distance, float dt, bool adaptive) =>
            1 - Mathf.Exp(-dt * (adaptive ? Mathf.Lerp(23, 115, Mathf.InverseLerp(.002f, .065f, distance)) : 55));

        public void Tick(int i, bool tracked, Vector3 point, Quaternion rotation, float dt)
        {
            if (dt <= 0) return;
            tracked = tracked && Supports(i);
            float strength = i < 2 ? Arms : i < 4 ? Legs : Chest;
            tracked &= strength > 0;
            if (!tracked && weights[i] == 0) return;
            if (tracked)
            {
                if (i == 4)
                {
                    if (!calibrated)
                    {
                        var forward = Vector3.ProjectOnPlane(solver.spine.headTarget.forward, Vector3.up);
                        if (forward.sqrMagnitude < .01f) return;
                        SetNeutral(Quaternion.Inverse(rotation) * Quaternion.LookRotation(forward));
                    }
                    var desired = rotation * neutral;
                    torso = weights[i] == 0 ? desired : Quaternion.Slerp(torso, desired,
                        Gain(Quaternion.Angle(torso, desired) * .006f, dt, Adaptive));
                    var basis = PelvisFrame ?? (bones.root ? Quaternion.Euler(0, bones.root.eulerAngles.y, 0) : Quaternion.identity);
                    var angles = (Quaternion.Inverse(basis) * torso).eulerAngles;
                    float pitch = Mathf.Clamp(Mathf.DeltaAngle(0, angles.x), -45, 65);
                    float yaw = Mathf.Clamp(Mathf.DeltaAngle(0, angles.y), -80, 80);
                    roll = Mathf.Clamp(Mathf.DeltaAngle(0, angles.z), -35, 35);
                    point = bones.chest.position + basis * Quaternion.Euler(pitch, yaw, 0) * Vector3.forward * 2;
                }
                else point += rotation * mounts[i];

                if (weights[i] == 0)
                {
                    Save(i);
                    if (!goals[i])
                    {
                        goals[i] = new GameObject("ExtendedTracker " + i).transform;
                        goals[i].SetParent(owner, false);
                    }
                    filtered[i] = point;
                }
                else filtered[i] = i == 4 ? point : Vector3.Lerp(filtered[i], point,
                    Gain(Vector3.Distance(point, filtered[i]), dt, Adaptive));
            }
            weights[i] = Mathf.MoveTowards(weights[i], tracked ? strength : 0, dt * 6);
            float w = weights[i];
            if (w > 0)
            {
                float mix = Mathf.SmoothStep(0, 1, w / Mathf.Max(.01f, strength));
                goals[i].position = saved[i] && original[i] > 0 ?
                    Vector3.Lerp(saved[i].position, filtered[i], mix) : filtered[i];
                if (saved[i]) w = Mathf.Lerp(original[i], w, mix);
                if (i == 4 && bones.chest)
                    solver.AddRotationOffset(IKSolverVR.RotationOffset.Chest,
                        Quaternion.AngleAxis(roll * weights[i], torso * Vector3.forward));
            }
            Apply(i, w);
        }

        void Save(int i)
        {
            switch (i)
            {
                case 0: saved[i] = solver.leftArm.bendGoal; original[i] = solver.leftArm.bendGoalWeight; break;
                case 1: saved[i] = solver.rightArm.bendGoal; original[i] = solver.rightArm.bendGoalWeight; break;
                case 2: saved[i] = solver.leftLeg.bendGoal; original[i] = solver.leftLeg.bendGoalWeight; break;
                case 3: saved[i] = solver.rightLeg.bendGoal; original[i] = solver.rightLeg.bendGoalWeight; break;
                case 4: saved[i] = solver.spine.chestGoal; original[i] = solver.spine.chestGoalWeight; break;
            }
        }

        void Apply(int i, float weight)
        {
            var goal = weight > 0 ? goals[i] : saved[i];
            if (weight == 0) weight = original[i];
            switch (i)
            {
                case 0: solver.leftArm.bendGoal = goal; solver.leftArm.bendGoalWeight = weight; break;
                case 1: solver.rightArm.bendGoal = goal; solver.rightArm.bendGoalWeight = weight; break;
                case 2: solver.leftLeg.bendGoal = goal; solver.leftLeg.bendGoalWeight = weight; break;
                case 3: solver.rightLeg.bendGoal = goal; solver.rightLeg.bendGoalWeight = weight; break;
                case 4: solver.spine.chestGoal = goal; solver.spine.chestGoalWeight = weight; break;
            }
        }

        public void Dispose()
        {
            for (int i = 0; i < goals.Length; i++)
            {
                if (weights[i] > 0) Apply(i, 0);
                if (goals[i]) Object.Destroy(goals[i].gameObject);
            }
        }
    }
}
