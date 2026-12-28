using System;
using RootMotion.FinalIK;
using Rycia.ExtendedTracking;
using UnityEngine;
using Object = UnityEngine.Object;

// Run in an isolated Unity editor with FinalIK and src/ExtraGoals.cs.
public static class RoleTests
{
    static void Require(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public static void Run()
    {
        var root = new GameObject("TestRig").transform;
        var refs = new VRIK.References {
            leftForearm = root, rightForearm = root, leftCalf = root, rightCalf = root, chest = root
        };
        for (int mask = 0; mask < 32; mask++)
        {
            var solver = new IKSolverVR();
            solver.spine.headTarget = root;
            solver.leftArm.bendGoal = solver.rightArm.bendGoal = root;
            solver.leftLeg.bendGoal = solver.rightLeg.bendGoal = solver.spine.chestGoal = root;
            solver.leftArm.bendGoalWeight = solver.rightArm.bendGoalWeight = .2f;
            solver.leftLeg.bendGoalWeight = solver.rightLeg.bendGoalWeight = solver.spine.chestGoalWeight = .2f;
            var driver = new ExtraGoals(solver, refs, root);
            for (int frame = 0; frame < 60; frame++)
            {
                for (int i = 0; i < 5; i++)
                    driver.Tick(i, frame < 30 && (mask & (1 << i)) != 0, Vector3.one, Quaternion.identity, 1f / 90);
                if (frame != 29 && frame != 59) continue;
                var goals = new[] { solver.leftArm.bendGoal, solver.rightArm.bendGoal,
                    solver.leftLeg.bendGoal, solver.rightLeg.bendGoal, solver.spine.chestGoal };
                var weights = new[] { solver.leftArm.bendGoalWeight, solver.rightArm.bendGoalWeight,
                    solver.leftLeg.bendGoalWeight, solver.rightLeg.bendGoalWeight, solver.spine.chestGoalWeight };
                for (int i = 0; i < 5; i++)
                {
                    bool active = frame == 29 && (mask & (1 << i)) != 0;
                    Require(active ? goals[i] && goals[i] != root && weights[i] > .7f
                        : goals[i] == root && weights[i] == .2f, $"mask={mask} frame={frame} role={i}");
                }
            }
        }
        refs.chest = null;
        var partial = new IKSolverVR();
        partial.spine.headTarget = root;
        var missing = new ExtraGoals(partial, refs, root);
        missing.Tick(4, true, Vector3.zero, Quaternion.identity, .05f);
        missing.Tick(0, true, Vector3.one, Quaternion.identity, .05f);
        Require(!partial.spine.chestGoal && partial.leftArm.bendGoal, "Missing chest blocked an elbow");
        Object.DestroyImmediate(root.gameObject);
        Debug.Log("PASS 32 role combinations, goal restoration, missing chest");
    }
}
