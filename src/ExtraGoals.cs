using RootMotion.FinalIK;
using UnityEngine;

namespace Rycia.ExtendedTracking
{
    // Each role owns only its own goal, and only while it has a valid pose.
    public sealed class ExtraGoals
    {
        readonly IKSolverVR solver;
        readonly VRIK.References bones;
        readonly Transform owner;
        readonly Transform[] goals = new Transform[5];
        readonly float[] weights = new float[5];
        readonly Transform[] saved = new Transform[5];
        readonly float[] original = new float[5];
        Quaternion neutral;
        bool calibrated;

        public ExtraGoals(IKSolverVR solver, VRIK.References bones, Transform owner)
        {
            this.solver = solver;
            this.bones = bones;
            this.owner = owner;
        }

        public bool Supports(int index)
        {
            switch (index)
            {
                case 0: return bones.leftForearm && solver.leftArm != null;
                case 1: return bones.rightForearm && solver.rightArm != null;
                case 2: return bones.leftCalf && solver.leftLeg != null;
                case 3: return bones.rightCalf && solver.rightLeg != null;
                case 4: return bones.chest && solver.spine != null && solver.spine.headTarget;
                default: return false;
            }
        }

        public void Tick(int i, bool tracked, Vector3 point, Quaternion rotation, float dt)
        {
            if (dt <= 0) return;
            tracked = tracked && Supports(i);
            if (!tracked && weights[i] == 0) return;
            if (tracked)
            {
                if (i == 4)
                {
                    // Sample neutral once when IK resumes after stock calibration.
                    if (!calibrated)
                    {
                        var forward = Vector3.ProjectOnPlane(solver.spine.headTarget.forward, Vector3.up);
                        if (forward.sqrMagnitude < .01f) return;
                        neutral = Quaternion.Inverse(rotation) * Quaternion.LookRotation(forward);
                        calibrated = true;
                    }
                    // FinalIK expects a look-at point rather than a tracker position.
                    point = bones.chest.position + (rotation * neutral) * Vector3.forward * 2f;
                }
                if (weights[i] == 0)
                {
                    Save(i);
                    if (!goals[i])
                    {
                        goals[i] = new GameObject("ExtendedTracker " + i).transform;
                        goals[i].SetParent(owner, false);
                    }
                    goals[i].position = point;
                }
                else
                    goals[i].position = Vector3.Lerp(goals[i].position, point, 1 - Mathf.Exp(-55 * dt));
            }

            float target = tracked ? (i < 2 ? .90f : i < 4 ? .85f : .80f) : 0;
            weights[i] = Mathf.MoveTowards(weights[i], target, dt * 6);
            Apply(i, weights[i]);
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
